namespace IpConfig.Models;

/// <summary>Preferenze dell'app, salvate in settings.json.</summary>
public sealed class AppSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 1140;
    public double Height { get; set; } = 700;
    public bool Maximized { get; set; }

    public bool Dark { get; set; }
    public bool ShowTools { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;

    public string? LastAdapter { get; set; }
    public Guid? LastProfile { get; set; }
}
