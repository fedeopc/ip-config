using System.Net;
using System.Net.NetworkInformation;
using System.Numerics;
using System.Runtime.InteropServices;
using IpConfig.Models;

namespace IpConfig.Services;

/// <summary>Ping e scansione della subnet.</summary>
public sealed class ToolsService
{
    private const int MaxParallelPings = 64;

    public async Task PingAsync(string host, int count, IProgress<string> output, CancellationToken ct)
    {
        using var ping = new Ping();
        int sent = 0, received = 0;

        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            sent++;
            try
            {
                var reply = await ping.SendPingAsync(host, TimeSpan.FromSeconds(1), null, null, ct);
                if (reply.Status == IPStatus.Success)
                {
                    received++;
                    var ms = reply.RoundtripTime < 1 ? "<1" : reply.RoundtripTime.ToString();
                    output.Report($"Risposta da {reply.Address}: {ms} ms");
                }
                else
                {
                    output.Report(Describe(reply.Status));
                }
            }
            catch (PingException ex)
            {
                output.Report("Host non trovato: " + (ex.InnerException?.Message ?? ex.Message));
                return;
            }

            if (i < count - 1) await Task.Delay(1000, ct);
        }

        output.Report($"Inviati {sent}, ricevuti {received}, persi {sent - received}");
    }

    /// <summary>La rete che verrà scansionata (le reti più grandi di /22 vengono ridotte alla /24 dell'IP).</summary>
    public static (uint Network, int Prefix) GetScanRange(IPAddress ip, IPAddress mask)
    {
        var maskValue = IpTools.ToUInt(mask);
        var prefix = BitOperations.PopCount(maskValue);
        if (prefix < 22)
        {
            prefix = 24;
            maskValue = 0xFFFFFF00;
        }
        return (IpTools.ToUInt(ip) & maskValue, prefix);
    }

    public static string DescribeRange(IPAddress ip, IPAddress mask)
    {
        var (network, prefix) = GetScanRange(ip, mask);
        return $"{IpTools.FromUInt(network)}/{prefix}";
    }

    public async Task ScanAsync(IPAddress ip, IPAddress mask, IProgress<ScanResult> found,
        IProgress<(int Done, int Total)> progress, CancellationToken ct)
    {
        var (network, prefix) = GetScanRange(ip, mask);
        var own = IpTools.ToUInt(ip);
        var broadcast = network | (prefix == 32 ? 0u : uint.MaxValue >> prefix);

        var hosts = new List<uint>();
        for (var h = network + 1; h < broadcast; h++)
            if (h != own) hosts.Add(h);

        var done = 0;
        var total = hosts.Count;
        using var gate = new SemaphoreSlim(MaxParallelPings);

        var tasks = hosts.Select(async host =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var address = IpTools.FromUInt(host);
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(700), null, null, ct).ConfigureAwait(false);
                if (reply.Status == IPStatus.Success)
                {
                    var mac = await Task.Run(() => GetMac(address), ct).ConfigureAwait(false);
                    var name = await ResolveNameAsync(address).ConfigureAwait(false);
                    found.Report(new ScanResult(address.ToString(), host, name, mac, reply.RoundtripTime));
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Host che non risponde o errore di rete: lo ignoriamo.
            }
            finally
            {
                gate.Release();
                progress.Report((Interlocked.Increment(ref done), total));
            }
        }).ToList();

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private static async Task<string> ResolveNameAsync(IPAddress address)
    {
        try
        {
            var lookup = Dns.GetHostEntryAsync(address);
            var winner = await Task.WhenAny(lookup, Task.Delay(800)).ConfigureAwait(false);
            if (winner == lookup && lookup.IsCompletedSuccessfully)
            {
                var name = lookup.Result.HostName;
                return name == address.ToString() ? "" : name;
            }
        }
        catch
        {
        }
        return "";
    }

    private static string GetMac(IPAddress address)
    {
        var mac = new byte[6];
        var length = (uint)mac.Length;
        var destination = BitConverter.ToUInt32(address.GetAddressBytes(), 0);
        if (SendARP(destination, 0, mac, ref length) != 0 || length == 0) return "";
        return string.Join(":", mac.Take((int)length).Select(b => b.ToString("X2")));
    }

    private static string Describe(IPStatus status) => status switch
    {
        IPStatus.TimedOut => "Richiesta scaduta",
        IPStatus.DestinationHostUnreachable => "Host di destinazione non raggiungibile",
        IPStatus.DestinationNetworkUnreachable => "Rete di destinazione non raggiungibile",
        IPStatus.TtlExpired => "TTL scaduto durante il transito",
        _ => status.ToString(),
    };

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddress, ref uint physicalAddressLength);
}
