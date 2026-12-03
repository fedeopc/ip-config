namespace IpConfig.Models;

/// <summary>Un dispositivo che ha risposto durante la scansione della subnet.</summary>
public sealed record ScanResult(string Ip, uint SortKey, string HostName, string Mac, long Ms)
{
    public string Detail => !string.IsNullOrEmpty(HostName) ? HostName : Mac;
}
