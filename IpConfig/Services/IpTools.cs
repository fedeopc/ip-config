using System.Net;
using System.Net.Sockets;
using System.Numerics;

namespace IpConfig.Services;

/// <summary>Funzioni di supporto per indirizzi IPv4 e subnet mask.</summary>
public static class IpTools
{
    public static bool IsValidIp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        return text.Split('.').Length == 4
            && IPAddress.TryParse(text, out var address)
            && address.AddressFamily == AddressFamily.InterNetwork;
    }

    public static uint ToUInt(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    }

    public static IPAddress FromUInt(uint value) =>
        new IPAddress(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });

    /// <summary>255.255.255.0 → 24. Restituisce -1 se la mask non è valida.</summary>
    public static int MaskToPrefix(string? mask)
    {
        if (!IsValidIp(mask)) return -1;
        var value = ToUInt(IPAddress.Parse(mask!.Trim()));
        return IsContiguous(value) ? BitOperations.PopCount(value) : -1;
    }

    public static string PrefixToMask(int prefix) =>
        FromUInt(prefix <= 0 ? 0u : uint.MaxValue << (32 - prefix)).ToString();

    /// <summary>
    /// Accetta "255.255.255.0", "24" o "/24" e restituisce la mask in forma estesa,
    /// oppure null se non è valida.
    /// </summary>
    public static string? NormalizeMask(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim().TrimStart('/');
        if (int.TryParse(text, out var prefix))
            return prefix is >= 1 and <= 32 ? PrefixToMask(prefix) : null;
        return MaskToPrefix(text) > 0 ? text : null;
    }

    private static bool IsContiguous(uint mask)
    {
        var inverted = ~mask;
        return (inverted & (inverted + 1)) == 0;
    }
}
