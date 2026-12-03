using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Principal;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using IpConfig.Models;
using IpConfig.Mvvm;
using IpConfig.Services;
using Microsoft.Win32;

namespace IpConfig.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const string AppTitle = "IP Config";

    private readonly NetworkService _network = new();
    private readonly ToolsService _tools = new();
    private readonly DispatcherTimer _refreshDebounce;

    private CancellationTokenSource? _pingCts;
    private CancellationTokenSource? _scanCts;
    private bool _refreshing;

    private Profile? _selectedProfile;
    private AdapterInfo? _selectedAdapter;
    private string _searchText = "";
    private string _statusMessage = "Pronto";
    private bool _isBusy;
    private string _pingTarget = "";
    private bool _isPinging;
    private bool _isScanning;
    private string _scanSummary = "Cerca i dispositivi che rispondono al ping sulla rete della scheda selezionata.";

    /// <summary>Viene sollevato dopo un'operazione: la tray lo mostra come notifica se la finestra è nascosta.</summary>
    public event Action<string>? Notification;

    public MainViewModel()
    {
        Settings = SettingsStore.Load();
        IsAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        List<Profile> loaded;
        try
        {
            loaded = ProfileStore.Load();
        }
        catch (Exception ex)
        {
            loaded = [];
            _statusMessage = "profiles.json non leggibile: " + ex.Message;
        }

        Profiles = new ObservableCollection<Profile>(loaded);
        if (Profiles.Count == 0)
            Profiles.Add(new Profile { Name = "DHCP automatico", Group = "Generali", UseDhcp = true });

        ProfilesView = new ListCollectionView(Profiles);
        ProfilesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Profile.Group)));
        ProfilesView.SortDescriptions.Add(new SortDescription(nameof(Profile.Group), ListSortDirection.Ascending));
        ProfilesView.SortDescriptions.Add(new SortDescription(nameof(Profile.Name), ListSortDirection.Ascending));
        ProfilesView.IsLiveGrouping = true;
        ProfilesView.IsLiveSorting = true;
        ProfilesView.LiveGroupingProperties.Add(nameof(Profile.Group));
        ProfilesView.LiveSortingProperties.Add(nameof(Profile.Group));
        ProfilesView.LiveSortingProperties.Add(nameof(Profile.Name));
        ProfilesView.Filter = FilterProfile;

        _selectedProfile = Profiles.FirstOrDefault(p => p.Id == Settings.LastProfile)
                           ?? ProfilesView.Cast<Profile>().FirstOrDefault();

        ScanResults.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasScanResults));

        ApplyCommand = new RelayCommand(async _ => await ApplyAsync(SelectedProfile, fromTray: false),
            _ => !IsBusy && SelectedProfile != null && SelectedAdapter != null);
        DhcpNowCommand = new RelayCommand(async _ => await DhcpNowAsync(), _ => !IsBusy && SelectedAdapter != null);
        ToggleAdapterCommand = new RelayCommand(async _ => await ToggleAdapterAsync(), _ => !IsBusy && SelectedAdapter != null);
        ReadFromAdapterCommand = new RelayCommand(_ => ReadFromAdapter(), _ => SelectedAdapter != null && SelectedProfile != null);
        RefreshCommand = new RelayCommand(async _ => await RefreshAdaptersAsync());

        NewProfileCommand = new RelayCommand(_ => NewProfile());
        DuplicateCommand = new RelayCommand(_ => DuplicateProfile(), _ => SelectedProfile != null);
        DeleteCommand = new RelayCommand(_ => DeleteProfile(), _ => SelectedProfile != null);
        SaveCommand = new RelayCommand(_ => SaveProfiles(showStatus: true));
        ImportCommand = new RelayCommand(_ => ImportProfiles());
        ExportCommand = new RelayCommand(_ => ExportProfiles(), _ => Profiles.Count > 0);

        SetDhcpModeCommand = new RelayCommand(_ => { if (SelectedProfile != null) SelectedProfile.UseDhcp = true; });
        SetStaticModeCommand = new RelayCommand(_ => { if (SelectedProfile != null) SelectedProfile.UseDhcp = false; });
        ToggleThemeCommand = new RelayCommand(_ => IsDark = !IsDark);
        ToggleToolsCommand = new RelayCommand(_ => ShowTools = !ShowTools);
        PingCommand = new RelayCommand(async _ => await PingAsync());
        PingHostCommand = new RelayCommand(async p =>
        {
            if (p is not string ip || IsPinging) return;
            PingTarget = ip;
            await PingAsync();
        });
        ScanCommand = new RelayCommand(async _ => await ScanAsync());

        ThemeService.Apply(Settings.Dark);

        // Se la rete cambia (cavo, DHCP, Wi-Fi) aggiorniamo le schede con un piccolo ritardo.
        _refreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _refreshDebounce.Tick += async (_, _) =>
        {
            _refreshDebounce.Stop();
            await RefreshAdaptersAsync();
        };
        NetworkChange.NetworkAddressChanged += (_, _) => ScheduleRefresh();
        NetworkChange.NetworkAvailabilityChanged += (_, _) => ScheduleRefresh();
    }

    // ---- Dati -------------------------------------------------------------------------------

    public AppSettings Settings { get; }
    public ObservableCollection<Profile> Profiles { get; }
    public ListCollectionView ProfilesView { get; }
    public ObservableCollection<AdapterInfo> Adapters { get; } = [];
    public ObservableCollection<string> PingOutput { get; } = [];
    public ObservableCollection<ScanResult> ScanResults { get; } = [];

    public bool IsAdmin { get; }
    public bool IsNotAdmin => !IsAdmin;

    public Profile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!Set(ref _selectedProfile, value)) return;
            Settings.LastProfile = value?.Id;
            OnPropertyChanged(nameof(HasProfile));
            OnPropertyChanged(nameof(HasNoProfile));
        }
    }

    public bool HasProfile => SelectedProfile != null;
    public bool HasNoProfile => SelectedProfile == null;

    public AdapterInfo? SelectedAdapter
    {
        get => _selectedAdapter;
        set
        {
            if (!Set(ref _selectedAdapter, value)) return;
            if (value != null) Settings.LastAdapter = value.Name;
            OnPropertyChanged(nameof(AdapterToggleText));
        }
    }

    public string AdapterToggleText => SelectedAdapter is { IsEnabled: false } ? "Abilita scheda" : "Disabilita scheda";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value ?? "")) return;
            ProfilesView.Refresh();
            OnPropertyChanged(nameof(IsSearchEmpty));
        }
    }

    public bool IsSearchEmpty => SearchText.Length == 0;

    public string StatusMessage
    {
        get => _statusMessage;
        set => Set(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value)) CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsDark
    {
        get => Settings.Dark;
        set
        {
            if (Settings.Dark == value) return;
            Settings.Dark = value;
            ThemeService.Apply(value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLight));
        }
    }

    public bool IsLight => !IsDark;

    public bool ShowTools
    {
        get => Settings.ShowTools;
        set
        {
            if (Settings.ShowTools == value) return;
            Settings.ShowTools = value;
            OnPropertyChanged();
        }
    }

    public string PingTarget
    {
        get => _pingTarget;
        set => Set(ref _pingTarget, value ?? "");
    }

    public bool IsPinging
    {
        get => _isPinging;
        private set
        {
            if (Set(ref _isPinging, value)) OnPropertyChanged(nameof(PingButtonText));
        }
    }

    public string PingButtonText => IsPinging ? "Ferma" : "Avvia";

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value)) OnPropertyChanged(nameof(ScanButtonText));
        }
    }

    public string ScanButtonText => IsScanning ? "Ferma" : "Scansiona";

    public string ScanSummary
    {
        get => _scanSummary;
        set => Set(ref _scanSummary, value);
    }

    public bool HasScanResults => ScanResults.Count > 0;

    // ---- Comandi ----------------------------------------------------------------------------

    public ICommand ApplyCommand { get; }
    public ICommand DhcpNowCommand { get; }
    public ICommand ToggleAdapterCommand { get; }
    public ICommand ReadFromAdapterCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand NewProfileCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand SetDhcpModeCommand { get; }
    public ICommand SetStaticModeCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleToolsCommand { get; }
    public ICommand PingCommand { get; }
    public ICommand PingHostCommand { get; }
    public ICommand ScanCommand { get; }

    // ---- Avvio e schede di rete -------------------------------------------------------------

    public async Task InitializeAsync()
    {
        await RefreshAdaptersAsync();
        if (!IsAdmin)
            StatusMessage = "Attenzione: senza privilegi di amministratore non è possibile cambiare IP.";
    }

    public async Task RefreshAdaptersAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var keep = SelectedAdapter?.Name ?? Settings.LastAdapter;
            var list = await Task.Run(() => _network.GetAdapters());

            Adapters.Clear();
            foreach (var adapter in list) Adapters.Add(adapter);

            SelectedAdapter = Adapters.FirstOrDefault(a => a.Name == keep)
                              ?? Adapters.FirstOrDefault(a => a.IsConnected)
                              ?? Adapters.FirstOrDefault();

            if (PingTarget.Length == 0 && SelectedAdapter is { Gateway.Length: > 0 } current)
                PingTarget = current.Gateway;
        }
        catch (Exception ex)
        {
            StatusMessage = "Impossibile leggere le schede di rete: " + ex.Message;
        }
        finally
        {
            _refreshing = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void ScheduleRefresh()
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            _refreshDebounce.Stop();
            _refreshDebounce.Start();
        });
    }

    private async Task ApplyAsync(Profile? profile, bool fromTray)
    {
        var adapter = SelectedAdapter;
        if (profile == null || adapter == null || IsBusy) return;

        var error = Validate(profile);
        if (error != null)
        {
            StatusMessage = error;
            Notification?.Invoke($"«{profile.Name}»: {error}");
            if (!fromTray) MessageBox.Show(error, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        IsBusy = true;
        StatusMessage = $"Applico «{profile.Name}» a {adapter.Name}…";
        try
        {
            var result = await _network.ApplyProfileAsync(adapter, profile);
            if (result.Success)
            {
                StatusMessage = $"Profilo «{profile.Name}» applicato a {adapter.Name}";
            }
            else
            {
                StatusMessage = "Errore: " + FirstLine(result.Message);
                if (!fromTray)
                    MessageBox.Show($"Non è stato possibile applicare il profilo.\n\n{result.Message}",
                        AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }

            Notification?.Invoke(StatusMessage);
            SaveProfiles(showStatus: false);

            // Windows impiega un attimo ad aggiornare lo stato della scheda.
            await Task.Delay(1500);
            await RefreshAdaptersAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ApplyFromTray(Profile profile)
    {
        SelectedProfile = profile;
        _ = ApplyAsync(profile, fromTray: true);
    }

    /// <summary>Ctrl+1…9: applica il profilo n-esimo della lista (nell'ordine visualizzato).</summary>
    public void ApplyByIndex(int index)
    {
        var profile = ProfilesView.Cast<Profile>().ElementAtOrDefault(index);
        if (profile == null) return;
        SelectedProfile = profile;
        _ = ApplyAsync(profile, fromTray: false);
    }

    private async Task DhcpNowAsync()
    {
        var adapter = SelectedAdapter;
        if (adapter == null) return;

        IsBusy = true;
        StatusMessage = $"Imposto {adapter.Name} in DHCP…";
        try
        {
            var result = await _network.SetDhcpAsync(adapter);
            StatusMessage = result.Success ? $"{adapter.Name} ora è in DHCP" : "Errore: " + FirstLine(result.Message);
            if (!result.Success) MessageBox.Show(result.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            await Task.Delay(1500);
            await RefreshAdaptersAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleAdapterAsync()
    {
        var adapter = SelectedAdapter;
        if (adapter == null) return;
        var enable = !adapter.IsEnabled;

        IsBusy = true;
        StatusMessage = enable ? $"Abilito {adapter.Name}…" : $"Disabilito {adapter.Name}…";
        try
        {
            var result = await _network.SetEnabledAsync(adapter, enable);
            StatusMessage = result.Success
                ? $"{adapter.Name} {(enable ? "abilitata" : "disabilitata")}"
                : "Errore: " + FirstLine(result.Message);
            if (!result.Success) MessageBox.Show(result.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            await Task.Delay(enable ? 3000 : 1500);
            await RefreshAdaptersAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ReadFromAdapter()
    {
        if (SelectedAdapter is not { } adapter || SelectedProfile is not { } profile) return;

        profile.UseDhcp = adapter.IsDhcp;
        profile.Ip = adapter.Ip;
        profile.Mask = adapter.Mask.Length > 0 ? adapter.Mask : profile.Mask;
        profile.Gateway = adapter.Gateway;
        profile.Dns1 = adapter.DnsServers.ElementAtOrDefault(0) ?? "";
        profile.Dns2 = adapter.DnsServers.ElementAtOrDefault(1) ?? "";
        StatusMessage = $"Configurazione di {adapter.Name} copiata in «{profile.Name}» (premi Salva per tenerla)";
    }

    // ---- Profili ----------------------------------------------------------------------------

    private bool FilterProfile(object item)
    {
        if (item is not Profile p) return false;
        if (SearchText.Length == 0) return true;
        return p.Name.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase)
            || p.Group.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase)
            || p.Ip.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    private void NewProfile()
    {
        SearchText = "";
        var profile = new Profile { Group = SelectedProfile?.Group ?? "Generali" };
        Profiles.Add(profile);
        SelectedProfile = profile;
        SaveProfiles(showStatus: false);
        StatusMessage = "Nuovo profilo creato: compila i campi e premi Salva";
    }

    private void DuplicateProfile()
    {
        if (SelectedProfile is not { } source) return;
        var copy = source.Clone();
        copy.Name = source.Name + " (copia)";
        Profiles.Add(copy);
        SelectedProfile = copy;
        SaveProfiles(showStatus: false);
        StatusMessage = $"Creata una copia di «{source.Name}»";
    }

    private void DeleteProfile()
    {
        if (SelectedProfile is not { } profile) return;
        var answer = MessageBox.Show($"Eliminare il profilo «{profile.Name}»?", AppTitle,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        Profiles.Remove(profile);
        SelectedProfile = ProfilesView.Cast<Profile>().FirstOrDefault();
        SaveProfiles(showStatus: false);
        StatusMessage = $"Profilo «{profile.Name}» eliminato";
    }

    public void SaveProfiles(bool showStatus)
    {
        try
        {
            ProfileStore.Save(Profiles);
            if (showStatus) StatusMessage = $"Profili salvati ({Profiles.Count})";
        }
        catch (Exception ex)
        {
            StatusMessage = "Impossibile salvare i profili: " + ex.Message;
        }
    }

    public void SaveAll()
    {
        SaveProfiles(showStatus: false);
        SettingsStore.Save(Settings);
    }

    private void ImportProfiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importa profili",
            Filter = "Profili IP Config (*.json)|*.json|Tutti i file (*.*)|*.*",
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var imported = ProfileStore.LoadFrom(dialog.FileName);
            foreach (var profile in imported)
            {
                profile.Id = Guid.NewGuid();
                Profiles.Add(profile);
            }
            SaveProfiles(showStatus: false);
            StatusMessage = $"Importati {imported.Count} profili";
        }
        catch (Exception ex)
        {
            MessageBox.Show("Il file non è un elenco di profili valido.\n\n" + ex.Message, AppTitle,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportProfiles()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta profili",
            Filter = "Profili IP Config (*.json)|*.json",
            FileName = "profili-ip-config.json",
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            // Si esportano i profili visibili: con la ricerca attiva puoi esportare solo un cliente.
            var visible = ProfilesView.Cast<Profile>().ToList();
            ProfileStore.SaveTo(dialog.FileName, visible);
            StatusMessage = $"Esportati {visible.Count} profili";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Controlla i campi e normalizza la mask (accetta anche "24" o "/24").</summary>
    private static string? Validate(Profile p)
    {
        if (p.UseDhcp) return null;

        if (!IpTools.IsValidIp(p.Ip)) return "Indirizzo IP non valido.";
        var mask = IpTools.NormalizeMask(p.Mask);
        if (mask == null) return "Subnet mask non valida (es. 255.255.255.0 oppure /24).";
        p.Mask = mask;
        p.Ip = p.Ip.Trim();

        if (p.Gateway.Trim().Length > 0 && !IpTools.IsValidIp(p.Gateway)) return "Gateway non valido.";
        if (p.Dns1.Trim().Length > 0 && !IpTools.IsValidIp(p.Dns1)) return "DNS primario non valido.";
        if (p.Dns2.Trim().Length > 0 && !IpTools.IsValidIp(p.Dns2)) return "DNS secondario non valido.";
        return null;
    }

    // ---- Strumenti --------------------------------------------------------------------------

    private async Task PingAsync()
    {
        if (IsPinging)
        {
            _pingCts?.Cancel();
            return;
        }

        var host = PingTarget.Trim();
        if (host.Length == 0) return;

        PingOutput.Clear();
        IsPinging = true;
        _pingCts = new CancellationTokenSource();
        var output = new Progress<string>(line => PingOutput.Add(line));
        try
        {
            await _tools.PingAsync(host, 4, output, _pingCts.Token);
        }
        catch (OperationCanceledException)
        {
            PingOutput.Add("Interrotto");
        }
        catch (Exception ex)
        {
            PingOutput.Add("Errore: " + ex.Message);
        }
        finally
        {
            IsPinging = false;
            _pingCts.Dispose();
            _pingCts = null;
        }
    }

    private async Task ScanAsync()
    {
        if (IsScanning)
        {
            _scanCts?.Cancel();
            return;
        }

        var adapter = SelectedAdapter;
        if (adapter == null || !IpTools.IsValidIp(adapter.Ip) || IpTools.MaskToPrefix(adapter.Mask) < 0)
        {
            ScanSummary = "La scheda selezionata non ha un indirizzo IPv4: collegala o applica un profilo.";
            return;
        }

        var ip = IPAddress.Parse(adapter.Ip);
        var mask = IPAddress.Parse(adapter.Mask);
        var range = ToolsService.DescribeRange(ip, mask);

        ScanResults.Clear();
        IsScanning = true;
        ScanSummary = $"Scansione di {range}…";
        _scanCts = new CancellationTokenSource();

        var found = new Progress<ScanResult>(result =>
        {
            var index = 0;
            while (index < ScanResults.Count && ScanResults[index].SortKey < result.SortKey) index++;
            ScanResults.Insert(index, result);
        });
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            if (IsScanning) ScanSummary = $"Scansione di {range}… {p.Done}/{p.Total}";
        });

        try
        {
            await _tools.ScanAsync(ip, mask, found, progress, _scanCts.Token);
            IsScanning = false;
            ScanSummary = $"Trovati {ScanResults.Count} dispositivi su {range} · clic su una riga per il ping";
        }
        catch (OperationCanceledException)
        {
            IsScanning = false;
            ScanSummary = $"Scansione interrotta · {ScanResults.Count} dispositivi trovati";
        }
        finally
        {
            IsScanning = false;
            _scanCts.Dispose();
            _scanCts = null;
        }
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? text;
}
