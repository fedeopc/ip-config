using System.ComponentModel;
using System.Windows;
using IpConfig.Models;
using IpConfig.ViewModels;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace IpConfig.Services;

/// <summary>Icona nella barra delle notifiche con il menu rapido dei profili.</summary>
public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly MainWindow _window;
    private readonly MainViewModel _vm;

    public TrayService(MainWindow window, MainViewModel vm)
    {
        _window = window;
        _vm = vm;

        var menu = new Forms.ContextMenuStrip();
        menu.Opening += OnMenuOpening;

        _icon = new Forms.NotifyIcon
        {
            Text = "IP Config",
            Icon = LoadIcon(),
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _window.RestoreFromTray();
        };

        _vm.Notification += OnNotification;
    }

    private void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        var menu = _icon.ContextMenuStrip!;
        menu.Items.Clear();

        var adapter = _vm.SelectedAdapter?.Name ?? "nessuna scheda";
        menu.Items.Add(new Forms.ToolStripLabel($"Applica a: {adapter}") { ForeColor = Drawing.SystemColors.GrayText });

        string? group = null;
        foreach (var profile in _vm.ProfilesView.Cast<Profile>())
        {
            if (profile.Group != group)
            {
                group = profile.Group;
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add(new Forms.ToolStripLabel(group) { Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold) });
            }

            var item = new Forms.ToolStripMenuItem($"{profile.Name}   ({profile.Subtitle})");
            item.Click += (_, _) => _vm.ApplyFromTray(profile);
            menu.Items.Add(item);
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        var open = new Forms.ToolStripMenuItem("Apri IP Config");
        open.Click += (_, _) => _window.RestoreFromTray();
        menu.Items.Add(open);

        var exit = new Forms.ToolStripMenuItem("Esci");
        exit.Click += (_, _) => _window.Close();
        menu.Items.Add(exit);

        e.Cancel = false;
    }

    private void OnNotification(string message)
    {
        if (!_window.IsVisible)
            _icon.ShowBalloonTip(2500, "IP Config", message, Forms.ToolTipIcon.Info);
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/IpConfig;component/Assets/app.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                return new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
            }
        }
        catch
        {
        }
        return Drawing.SystemIcons.Application;
    }

    public void Dispose()
    {
        _vm.Notification -= OnNotification;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
