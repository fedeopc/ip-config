using System.Text.Json.Serialization;
using IpConfig.Mvvm;
using IpConfig.Services;

namespace IpConfig.Models;

/// <summary>Un profilo di rete salvato (statico o DHCP).</summary>
public sealed class Profile : ObservableObject
{
    private string _name = "Nuovo profilo";
    private string _group = "Generali";
    private bool _useDhcp;
    private string _ip = "";
    private string _mask = "255.255.255.0";
    private string _gateway = "";
    private string _dns1 = "";
    private string _dns2 = "";

    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name
    {
        get => _name;
        set => Set(ref _name, value ?? "");
    }

    /// <summary>Cliente o impianto: i profili vengono raggruppati per questo campo.</summary>
    public string Group
    {
        get => _group;
        set => Set(ref _group, string.IsNullOrWhiteSpace(value) ? "Generali" : value.Trim());
    }

    public bool UseDhcp
    {
        get => _useDhcp;
        set
        {
            if (!Set(ref _useDhcp, value)) return;
            OnPropertyChanged(nameof(IsStatic));
            OnPropertyChanged(nameof(Subtitle));
        }
    }

    public string Ip
    {
        get => _ip;
        set { if (Set(ref _ip, value ?? "")) OnPropertyChanged(nameof(Subtitle)); }
    }

    public string Mask
    {
        get => _mask;
        set { if (Set(ref _mask, value ?? "")) OnPropertyChanged(nameof(Subtitle)); }
    }

    public string Gateway
    {
        get => _gateway;
        set => Set(ref _gateway, value ?? "");
    }

    public string Dns1
    {
        get => _dns1;
        set => Set(ref _dns1, value ?? "");
    }

    public string Dns2
    {
        get => _dns2;
        set => Set(ref _dns2, value ?? "");
    }

    [JsonIgnore]
    public bool IsStatic
    {
        get => !UseDhcp;
        set => UseDhcp = !value;
    }

    /// <summary>Riga sotto il nome nella lista dei profili.</summary>
    [JsonIgnore]
    public string Subtitle
    {
        get
        {
            if (UseDhcp) return "DHCP automatico";
            if (string.IsNullOrWhiteSpace(Ip)) return "IP da impostare";
            var prefix = IpTools.MaskToPrefix(Mask);
            return $"{Ip} /{(prefix < 0 ? "?" : prefix.ToString())}";
        }
    }

    public Profile Clone() => new()
    {
        Name = Name,
        Group = Group,
        UseDhcp = UseDhcp,
        Ip = Ip,
        Mask = Mask,
        Gateway = Gateway,
        Dns1 = Dns1,
        Dns2 = Dns2,
    };
}
