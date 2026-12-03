using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using IpConfig.Models;

namespace IpConfig.Services;

/// <summary>Legge le schede di rete e applica le configurazioni tramite netsh.</summary>
public sealed class NetworkService
{
    private static readonly Encoding ConsoleEncoding = GetConsoleEncoding();

    public IReadOnlyList<AdapterInfo> GetAdapters()
    {
        var nics = new Dictionary<string, NetworkInterface>(StringComparer.OrdinalIgnoreCase);
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            nics.TryAdd(nic.Name, nic);

        var result = new List<AdapterInfo>();

        // WMI vede anche le schede disabilitate, che NetworkInterface non elenca.
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT NetConnectionID, Description, MACAddress, NetEnabled, PhysicalAdapter " +
                "FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL");

            foreach (var mo in searcher.Get().Cast<ManagementObject>())
            {
                using (mo)
                {
                    if (mo["NetConnectionID"] is not string name || name.Length == 0) continue;
                    nics.TryGetValue(name, out var nic);
                    var enabled = mo["NetEnabled"] is bool e ? e : nic != null;
                    var physical = mo["PhysicalAdapter"] is bool p && p;
                    var description = mo["Description"] as string ?? nic?.Description ?? "";
                    result.Add(Build(name, description, mo["MACAddress"] as string, enabled, physical, nic));
                }
            }
        }
        catch (Exception)
        {
            result.Clear();
        }

        if (result.Count == 0)
        {
            foreach (var nic in nics.Values)
            {
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                result.Add(Build(nic.Name, nic.Description, null, true, true, nic));
            }
        }

        return result
            .OrderByDescending(a => a.IsPhysical)
            .ThenByDescending(a => a.IsConnected)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<CommandResult> ApplyProfileAsync(AdapterInfo adapter, Profile profile)
    {
        var name = adapter.Name;
        var steps = new List<string>();

        if (profile.UseDhcp)
        {
            // Se la scheda è già in DHCP netsh restituisce un errore: in quel caso saltiamo il passaggio.
            if (!adapter.IsDhcp)
                steps.Add($"interface ipv4 set address name=\"{name}\" source=dhcp");
            steps.Add($"interface ipv4 set dnsservers name=\"{name}\" source=dhcp");
        }
        else
        {
            var gateway = string.IsNullOrWhiteSpace(profile.Gateway)
                ? "gateway=none"
                : $"gateway={profile.Gateway.Trim()} gwmetric=1";
            steps.Add($"interface ipv4 set address name=\"{name}\" source=static address={profile.Ip.Trim()} mask={profile.Mask.Trim()} {gateway}");

            if (string.IsNullOrWhiteSpace(profile.Dns1))
            {
                steps.Add($"interface ipv4 set dnsservers name=\"{name}\" source=static address=none register=none validate=no");
            }
            else
            {
                steps.Add($"interface ipv4 set dnsservers name=\"{name}\" source=static address={profile.Dns1.Trim()} register=primary validate=no");
                if (!string.IsNullOrWhiteSpace(profile.Dns2))
                    steps.Add($"interface ipv4 add dnsservers name=\"{name}\" address={profile.Dns2.Trim()} index=2 validate=no");
            }
        }

        foreach (var step in steps)
        {
            var result = await RunNetshAsync(step);
            if (!result.Success) return result;
        }

        return CommandResult.Ok();
    }

    public Task<CommandResult> SetDhcpAsync(AdapterInfo adapter) =>
        ApplyProfileAsync(adapter, new Profile { UseDhcp = true });

    public Task<CommandResult> SetEnabledAsync(AdapterInfo adapter, bool enabled) =>
        RunNetshAsync($"interface set interface name=\"{adapter.Name}\" admin={(enabled ? "enabled" : "disabled")}");

    private static AdapterInfo Build(string name, string description, string? wmiMac, bool enabled, bool physical, NetworkInterface? nic)
    {
        string ip = "", mask = "", gateway = "", mac = wmiMac ?? "";
        string[] dns = [];
        bool dhcp = false, connected = false;
        long speed = 0;

        if (nic != null)
        {
            connected = nic.OperationalStatus == OperationalStatus.Up;
            speed = connected ? nic.Speed : 0;

            var props = nic.GetIPProperties();
            var unicast = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            if (unicast != null)
            {
                ip = unicast.Address.ToString();
                mask = unicast.IPv4Mask?.ToString() ?? "";
            }

            gateway = props.GatewayAddresses
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any))
                ?.ToString() ?? "";

            dns = props.DnsAddresses
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.ToString())
                .ToArray();

            try { dhcp = props.GetIPv4Properties()?.IsDhcpEnabled ?? false; }
            catch (NetworkInformationException) { }

            if (mac.Length == 0)
                mac = string.Join(":", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2")));
        }

        return new AdapterInfo
        {
            Name = name,
            Description = description,
            Mac = mac,
            Ip = ip,
            Mask = mask,
            Gateway = gateway,
            DnsServers = dns,
            IsEnabled = enabled,
            IsConnected = connected,
            IsDhcp = dhcp,
            IsPhysical = physical,
            Speed = speed,
        };
    }

    private static async Task<CommandResult> RunNetshAsync(string arguments)
    {
        var psi = new ProcessStartInfo("netsh", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = ConsoleEncoding,
            StandardErrorEncoding = ConsoleEncoding,
        };

        try
        {
            using var process = Process.Start(psi);
            if (process == null) return CommandResult.Fail("Impossibile avviare netsh.");

            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var text = ((await output) + (await error)).Trim();

            return process.ExitCode == 0
                ? CommandResult.Ok()
                : CommandResult.Fail(text.Length > 0 ? text : $"netsh ha restituito il codice {process.ExitCode}.");
        }
        catch (Exception ex)
        {
            return CommandResult.Fail(ex.Message);
        }
    }

    private static Encoding GetConsoleEncoding()
    {
        try
        {
            // netsh scrive con la code page OEM (850 in Italia): serve per leggere bene le lettere accentate.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.UTF8;
        }
    }
}
