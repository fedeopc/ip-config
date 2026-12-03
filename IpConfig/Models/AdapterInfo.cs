using IpConfig.Services;

namespace IpConfig.Models;

/// <summary>Fotografia dello stato di una scheda di rete.</summary>
public sealed class AdapterInfo
{
    /// <summary>Nome della connessione in Windows (es. "Ethernet 2"), usato da netsh.</summary>
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Mac { get; init; } = "";
    public string Ip { get; init; } = "";
    public string Mask { get; init; } = "";
    public string Gateway { get; init; } = "";
    public string[] DnsServers { get; init; } = [];
    public bool IsEnabled { get; init; }
    public bool IsConnected { get; init; }
    public bool IsDhcp { get; init; }
    public bool IsPhysical { get; init; }
    public long Speed { get; init; }

    public string StatusText
    {
        get
        {
            if (!IsEnabled) return "Disabilitata";
            if (!IsConnected) return "Non connessa";
            return SpeedText.Length == 0 ? "Connessa" : $"Connessa · {SpeedText}";
        }
    }

    public string SpeedText =>
        Speed >= 1_000_000_000 ? $"{Speed / 1_000_000_000d:0.#} Gbps" :
        Speed > 0 ? $"{Speed / 1_000_000d:0} Mbps" : "";

    public string IpText
    {
        get
        {
            if (string.IsNullOrEmpty(Ip)) return "—";
            var prefix = IpTools.MaskToPrefix(Mask);
            var text = prefix < 0 ? Ip : $"{Ip} /{prefix}";
            return IsDhcp ? text + " · DHCP" : text;
        }
    }

    public string GatewayText => string.IsNullOrEmpty(Gateway) ? "—" : Gateway;
    public string DnsText => DnsServers.Length == 0 ? "—" : string.Join(", ", DnsServers);
    public string MacText => string.IsNullOrEmpty(Mac) ? "—" : Mac;
}
