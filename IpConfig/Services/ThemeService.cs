using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace IpConfig.Services;

/// <summary>Cambia tema chiaro/scuro, anche per la barra del titolo di Windows.</summary>
public static class ThemeService
{
    public static void Apply(bool dark)
    {
        var app = Application.Current;
        if (app == null) return;

        var uri = new Uri($"pack://application:,,,/IpConfig;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute);
        app.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = uri };

        foreach (Window window in app.Windows)
            TitleBar.Apply(window, dark);
    }
}

internal static class TitleBar
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;

    public static void Apply(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var useDark = dark ? 1 : 0;
        DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));

        // Su Windows 11 colora la barra come la barra superiore dell'app (COLORREF = 0x00BBGGRR).
        var caption = dark ? 0x00251E1B : 0x00FFFFFF;
        DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
