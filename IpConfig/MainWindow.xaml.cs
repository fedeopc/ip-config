using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using IpConfig.Services;
using IpConfig.ViewModels;

namespace IpConfig;

public partial class MainWindow : Window
{
    private const double ToolsMinWidth = 980;
    private const double ToolsPreferredWidth = 1040;

    private readonly MainViewModel _vm;
    private TrayService? _tray;
    private WindowState _restoreState = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();

        _vm = new MainViewModel();
        DataContext = _vm;
        RestorePlacement();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        SourceInitialized += (_, _) => TitleBar.Apply(this, _vm.IsDark);
        Loaded += async (_, _) =>
        {
            _tray = new TrayService(this, _vm);
            await _vm.InitializeAsync();
        };
        StateChanged += OnStateChanged;
        SizeChanged += OnSizeChanged;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>Riapre la finestra dall'icona nella tray.</summary>
    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _restoreState;
        Activate();
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            _restoreState = WindowState;
            return;
        }

        if (_vm.Settings.MinimizeToTray) Hide();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Se si aprono gli strumenti con la finestra stretta, la allarghiamo quanto basta.
        if (e.PropertyName != nameof(MainViewModel.ShowTools) || !_vm.ShowTools) return;
        if (WindowState != WindowState.Normal || ActualWidth >= ToolsMinWidth) return;

        var area = SystemParameters.WorkArea;
        Width = Math.Min(ToolsPreferredWidth, area.Width);
        if (Left + Width > area.Right) Left = Math.Max(area.Left, area.Right - Width);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Se si restringe troppo la finestra, il pannello strumenti si chiude da solo.
        if (IsLoaded && _vm.ShowTools && ActualWidth < ToolsMinWidth)
            _vm.ShowTools = false;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            _ = _vm.RefreshAdaptersAsync();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        var index = e.Key switch
        {
            >= Key.D1 and <= Key.D9 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
            _ => -1,
        };
        if (index < 0) return;

        _vm.ApplyByIndex(index);
        e.Handled = true;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        SavePlacement();
        _vm.SaveAll();
        _tray?.Dispose();
        _tray = null;
    }

    private void RestorePlacement()
    {
        var s = _vm.Settings;
        if (s.Width >= MinWidth) Width = s.Width;
        if (s.Height >= MinHeight) Height = s.Height;

        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

        if (s.Left is double left && s.Top is double top && screen.IntersectsWith(new Rect(left, top, Width, 40)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (s.Maximized)
        {
            WindowState = WindowState.Maximized;
            _restoreState = WindowState.Maximized;
        }
    }

    private void SavePlacement()
    {
        var s = _vm.Settings;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (!bounds.IsEmpty)
        {
            s.Left = bounds.Left;
            s.Top = bounds.Top;
            s.Width = bounds.Width;
            s.Height = bounds.Height;
        }
        s.Maximized = WindowState == WindowState.Maximized
                      || (WindowState == WindowState.Minimized && _restoreState == WindowState.Maximized);
    }
}
