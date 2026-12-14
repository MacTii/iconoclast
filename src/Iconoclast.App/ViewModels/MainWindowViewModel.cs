using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Devices;

namespace Iconoclast.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private readonly List<AppRowViewModel> _allApps = [];

    // Icons load lazily per visible row. The gate caps concurrent device reads so scrolling
    // stays responsive; extracted icons are cached on disk so later runs are instant.
    private readonly SemaphoreSlim _iconGate = new(4, 4);
    private static readonly string IconCacheDir =
        Path.Combine(Path.GetTempPath(), "iconoclast-icons");

    // Serializes device operations: selecting a device loads apps while RefreshDevices
    // is still running, so instead of dropping overlapping calls we queue them.
    private readonly SemaphoreSlim _gate = new(1, 1);

    public MainWindowViewModel(DeviceManager manager)
    {
        _manager = manager;
        Files = new FilesViewModel(manager);
        Photos = new PhotosViewModel(manager);
        Screen = new ScreenViewModel(manager);
        Console = new ConsoleViewModel(manager);
        Logcat = new LogcatViewModel(manager);
        History = new HistoryViewModel(manager);
        _statusMessage = "Connect a phone with USB debugging enabled and click “Refresh”.";
        _ = RefreshDevicesCommand.ExecuteAsync(null);
    }

    public ObservableCollection<Device> Devices { get; } = [];
    public ObservableCollection<AppRowViewModel> Apps { get; } = [];
    public ObservableCollection<DeviceSpec> Specs { get; } = [];
    public ObservableCollection<SpecGroupVm> SpecGroups { get; } = [];

    // Buckets the flat spec rows into Dashboard cards. Manufacturer/Model are shown in the
    // hero header instead, so they are omitted here; anything unmatched lands in a trailing group.
    private static readonly (string Icon, string Title, string[] Labels)[] SpecGroupDefs =
    [
        ("\U0001F527", "Hardware", ["Chipset", "CPU cores", "CPU ABI", "Baseband"]),
        ("\U0001F916", "Software", ["Android", "API level", "Build", "Build date", "Security patch", "Kernel"]),
        ("\U0001F5A5", "Display", ["Resolution", "Density"]),
        ("⚡", "Power", ["Battery voltage", "Battery type"]),
        ("\U0001F512", "Security", ["Encryption", "SELinux", "Secure boot", "Bootloader"]),
        ("\U0001F3F7", "Device", ["Code name", "Serial", "Uptime"]),
    ];

    private void RebuildSpecGroups()
    {
        SpecGroups.Clear();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Manufacturer", "Model" };
        foreach (var (icon, title, labels) in SpecGroupDefs)
        {
            var items = new List<DeviceSpec>();
            foreach (var label in labels)
            {
                var spec = Specs.FirstOrDefault(s => string.Equals(s.Label, label, StringComparison.OrdinalIgnoreCase));
                if (spec is not null) { items.Add(spec); used.Add(label); }
            }
            if (items.Count > 0)
                SpecGroups.Add(new SpecGroupVm(icon, title, items));
        }
        var leftover = Specs.Where(s => !used.Contains(s.Label)).ToList();
        if (leftover.Count > 0)
            SpecGroups.Add(new SpecGroupVm("\U0001F4CB", "More", leftover));
    }

    public FilesViewModel Files { get; }
    public PhotosViewModel Photos { get; }
    public ScreenViewModel Screen { get; }
    public ConsoleViewModel Console { get; }
    public LogcatViewModel Logcat { get; }
    public HistoryViewModel History { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WifiButtonText))]
    [NotifyPropertyChangedFor(nameof(BrandFilterText))]
    private Device? _selectedDevice;
    [ObservableProperty] private AppRowViewModel? _selectedApp;

    // Wireless endpoints are addressed as "ip:port"; a USB serial never contains a colon.
    public string WifiButtonText =>
        SelectedDevice?.Serial.Contains(':') == true ? "Disconnect Wi-Fi" : "Connect over Wi-Fi";

    public string BrandFilterText =>
        SelectedDevice?.Manufacturer is { Length: > 0 } m ? $"{m} only" : "Brand only";
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private bool _showSystem = true;
    [ObservableProperty] private bool _showUser = true;
    [ObservableProperty] private bool _brandOnly;
    [ObservableProperty] private int _selectedCount;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage;
    [ObservableProperty] private string _batterySummary = "—";
    [ObservableProperty] private string _storageSummary = "—";
    [ObservableProperty] private string _memorySummary = "—";
    [ObservableProperty] private string _deviceSpec = "No device";
    [ObservableProperty] private double _memoryPercent;
    [ObservableProperty] private double _storagePercent;
    [ObservableProperty] private double _batteryPercent;
    [ObservableProperty] private bool _hasDevice;

    partial void OnSelectedDeviceChanged(Device? value) => _ = LoadSelectedDeviceAsync();
    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnShowSystemChanged(bool value) => ApplyFilter();
    partial void OnShowUserChanged(bool value) => ApplyFilter();
    partial void OnBrandOnlyChanged(bool value) => ApplyFilter();

    [RelayCommand]
    private Task RefreshDevicesAsync() => RunAsync(async () =>
    {
        var devices = await _manager.GetDevicesAsync();
        Devices.Clear();
        foreach (var d in devices)
            Devices.Add(d);

        // Setting SelectedDevice triggers LoadSelectedDeviceAsync, which joins the queue.
        SelectedDevice = Devices.FirstOrDefault(d => d.State == DeviceConnectionState.Online)
                         ?? Devices.FirstOrDefault();

        StatusMessage = Devices.Count switch
        {
            0 => "No devices detected. Check the cable and USB debugging authorization.",
            1 => $"Device detected: {Devices[0].DisplayName}.",
            _ => $"Detected {Devices.Count} devices."
        };
    });

    [RelayCommand]
    private Task ToggleWifiAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
        {
            StatusMessage = "Select a device first.";
            return;
        }

        if (device.Serial.Contains(':'))
        {
            await _manager.DisconnectWifiAsync(device.Serial);
            await ReloadDevicesCoreAsync();
            SelectedDevice = Devices.FirstOrDefault(d => d.State == DeviceConnectionState.Online)
                             ?? Devices.FirstOrDefault();
            StatusMessage = $"Disconnected {device.Serial}.";
            return;
        }

        StatusMessage = "Enabling wireless debugging…";
        var endpoint = await _manager.ConnectOverWifiAsync(device.Serial);
        await ReloadDevicesCoreAsync();
        // Prefer the new wireless endpoint so the user can unplug straight away.
        SelectedDevice = Devices.FirstOrDefault(d => d.Serial == endpoint) ?? SelectedDevice;
        StatusMessage = $"Connected over Wi-Fi ({endpoint}). You can unplug the USB cable now.";
    });

    // Repopulates the device list without re-selecting; callers set SelectedDevice themselves.
    private async Task ReloadDevicesCoreAsync()
    {
        var devices = await _manager.GetDevicesAsync();
        Devices.Clear();
        foreach (var d in devices)
            Devices.Add(d);
    }

    [RelayCommand]
    private Task RefreshDiagnosticsAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is { } device)
            await LoadDiagnosticsCoreAsync(device.Serial);
    });

    [RelayCommand]
    private Task TrimCachesAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;
        await _manager.TrimCachesAsync(device.Serial);
        StatusMessage = "Global cache trimmed.";
    });

    [RelayCommand]
    private Task UninstallAsync() => ApplyToSelectedAsync(ChangeAction.UninstallForUser, "Uninstall");

    [RelayCommand]
    private Task ReinstallAsync() => ApplyToSelectedAsync(ChangeAction.Reinstall, "Reinstall");

    [RelayCommand]
    private Task DisableAsync() => ApplyToSelectedAsync(ChangeAction.Disable, "Disable");

    [RelayCommand]
    private Task EnableAsync() => ApplyToSelectedAsync(ChangeAction.Enable, "Enable");

    [RelayCommand]
    private Task UndoLastAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;

        var history = await _manager.GetHistoryAsync(device.Serial);
        var last = history.FirstOrDefault(r => r.Succeeded && !r.Reverted && IsReversible(r.Action));
        if (last is null)
        {
            StatusMessage = "Nothing to undo.";
            return;
        }

        await _manager.UndoAsync(last);
        await LoadAppsCoreAsync(device.Serial);
        StatusMessage = $"Undone: {last.PackageName}.";
    });

    // Actions apply to every checked row, or to the focused row when nothing is checked.
    private Task ApplyToSelectedAsync(ChangeAction action, string verb) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
        {
            StatusMessage = "Select a device first.";
            return;
        }

        var targets = CheckedRows();
        if (targets.Count == 0 && SelectedApp is { } focused)
            targets = [focused];
        if (targets.Count == 0)
        {
            StatusMessage = "Select an app (or tick several) first.";
            return;
        }

        if (targets.Count == 1)
        {
            var row = targets[0];
            var record = await _manager.ApplyAsync(device.Serial, row.ToModel(), action);
            if (record.Succeeded)
            {
                row.State = StateAfter(action);
                StatusMessage = $"{verb}: {row.PackageName} — OK.";
            }
            else
            {
                StatusMessage = $"{verb}: {row.PackageName} — error: {record.Detail}";
            }
        }
        else
        {
            int ok = 0, failed = 0;
            foreach (var row in targets)
            {
                var record = await _manager.ApplyAsync(device.Serial, row.ToModel(), action);
                if (record.Succeeded)
                {
                    row.State = StateAfter(action);
                    ok++;
                }
                else
                {
                    failed++;
                }
            }
            StatusMessage = failed == 0
                ? $"{verb}: {ok} apps — OK."
                : $"{verb}: {ok} OK, {failed} failed.";
        }

        History.SetDevice(device.Serial);
    });

    private List<AppRowViewModel> CheckedRows() => _allApps.Where(a => a.IsSelected).ToList();

    // Tick apps by risk tier so a whole profile can be actioned in one go.
    [RelayCommand]
    private void SelectProfile(string profile)
    {
        var tiers = profile switch
        {
            "Safe" => new[] { RiskLevel.Recommended },
            "Recommended" => [RiskLevel.Recommended, RiskLevel.Advanced],
            "Aggressive" => [RiskLevel.Recommended, RiskLevel.Advanced, RiskLevel.Expert],
            _ => Array.Empty<RiskLevel>()
        };

        foreach (var app in _allApps)
            app.IsSelected = tiers.Contains(app.Risk);

        UpdateSelectedCount();
        StatusMessage = SelectedCount == 0
            ? "Selection cleared."
            : $"Selected {SelectedCount} apps ({profile}). Review, then pick an action.";
    }

    private void UpdateSelectedCount() => SelectedCount = _allApps.Count(a => a.IsSelected);

    private Task LoadSelectedDeviceAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
        {
            _allApps.Clear();
            Apps.Clear();
            SelectedCount = 0;
            BatterySummary = "—";
            StorageSummary = "—";
            MemorySummary = "—";
            DeviceSpec = "No device";
            MemoryPercent = StoragePercent = BatteryPercent = 0;
            HasDevice = false;
            Specs.Clear();
            SpecGroups.Clear();
            Files.SetDevice(null);
            Photos.SetDevice(null);
            Screen.SetDevice(null);
            Console.SetDevice(null);
            Logcat.SetDevice(null);
            History.SetDevice(null);
            return;
        }

        var android = string.IsNullOrWhiteSpace(device.AndroidVersion) ? "?" : device.AndroidVersion;
        DeviceSpec = $"{device.DisplayName} · Android {android} (SDK {device.SdkLevel})";
        // Show the hero as soon as the device is known; it binds to the Device fields, not the
        // slower specification load, so it should not wait for RebuildSpecGroups.
        HasDevice = true;

        Files.SetDevice(device.Serial);
        Photos.SetDevice(device.Serial);
        Screen.SetDevice(device.Serial);
        Console.SetDevice(device.Serial);
        Logcat.SetDevice(device.Serial);
        History.SetDevice(device.Serial);

        await LoadAppsCoreAsync(device.Serial);
        await LoadDiagnosticsCoreAsync(device.Serial);
    });

    // *Core — no semaphore; called only from within RunAsync, which already holds the queue.
    private async Task LoadAppsCoreAsync(string serial)
    {
        var apps = await _manager.GetAppsAsync(serial);
        _allApps.Clear();
        foreach (var app in apps)
        {
            var row = new AppRowViewModel(app);
            row.PropertyChanged += OnAppRowChanged;
            _allApps.Add(row);
        }
        UpdateSelectedCount();
        ApplyFilter();
        StatusMessage = $"Loaded {_allApps.Count} packages.";
    }

    private void OnAppRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppRowViewModel.IsSelected))
            UpdateSelectedCount();
    }

    private async Task LoadDiagnosticsCoreAsync(string serial)
    {
        var battery = await _manager.GetBatteryAsync(serial);
        var storage = await _manager.GetStorageAsync(serial);
        var memory = await _manager.GetMemoryAsync(serial);

        var temp = battery.TemperatureCelsius is { } c ? $", {c:0.0} °C" : string.Empty;
        BatterySummary = battery.LevelPercent is { } level
            ? $"{level}%{temp} ({battery.Status ?? "—"}, health: {battery.Health ?? "—"})"
            : "no data";
        BatteryPercent = battery.LevelPercent ?? 0;

        StorageSummary = storage is { TotalBytes: { } sTotal, FreeBytes: { } sFree }
            ? $"{Gib(sFree)} free of {Gib(sTotal)}"
            : "no data";
        StoragePercent = (storage.UsedFraction ?? 0) * 100;

        MemorySummary = memory is { TotalBytes: { } mTotal, UsedBytes: { } mUsed }
            ? $"{Gib(mUsed)} / {Gib(mTotal)} used"
            : "no data";
        MemoryPercent = (memory.UsedFraction ?? 0) * 100;

        var specs = await _manager.GetSpecificationAsync(serial);
        Specs.Clear();
        foreach (var spec in specs)
            Specs.Add(spec);
        RebuildSpecGroups();
    }

    private void ApplyFilter()
    {
        IEnumerable<AppRowViewModel> query = _allApps;

        if (!ShowSystem)
            query = query.Where(a => a.Type != AppType.System);
        if (!ShowUser)
            query = query.Where(a => a.Type != AppType.User);

        var term = SearchText?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(a => a.PackageName.Contains(term, StringComparison.OrdinalIgnoreCase));

        if (BrandOnly)
        {
            var prefixes = BrandPrefixes(SelectedDevice?.Manufacturer);
            if (prefixes.Length > 0)
                query = query.Where(a => prefixes.Any(p => a.PackageName.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
        }

        Apps.Clear();
        foreach (var app in query)
            Apps.Add(app);
    }

    // Called by the view as each grid row is realized; kicks off a one-time background fetch of
    // the app's real icon. Failures and icon-less apps silently keep the monogram placeholder.
    public void RequestAppIcon(AppRowViewModel row)
    {
        if (row.Icon is not null || row.IconRequested)
            return;
        row.IconRequested = true;
        _ = LoadAppIconAsync(row);
    }

    private async Task LoadAppIconAsync(AppRowViewModel row)
    {
        try
        {
            if (SelectedDevice is not { } device)
                return;

            var cacheFile = Path.Combine(IconCacheDir, row.PackageName + ".img");
            byte[]? bytes = File.Exists(cacheFile) ? await File.ReadAllBytesAsync(cacheFile) : null;

            if (bytes is null)
            {
                await _iconGate.WaitAsync();
                try { bytes = await _manager.GetAppIconAsync(device.Serial, row.PackageName, row.ApkPath); }
                finally { _iconGate.Release(); }

                if (bytes is { Length: > 0 })
                {
                    Directory.CreateDirectory(IconCacheDir);
                    await File.WriteAllBytesAsync(cacheFile, bytes);
                }
            }

            if (bytes is not { Length: > 0 })
                return;

            using var stream = new MemoryStream(bytes);
            var bitmap = Bitmap.DecodeToWidth(stream, 48);
            Dispatcher.UIThread.Post(() => row.Icon = bitmap);
        }
        catch
        {
            // Keep the placeholder; a missing icon is not worth surfacing.
        }
    }

    // Package-name prefixes used by each phone maker for its own preinstalled apps, so "Brand only"
    // can isolate the manufacturer's bloat. Unknown makers fall back to "com.<maker>.".
    private static string[] BrandPrefixes(string? manufacturer) => (manufacturer?.Trim().ToLowerInvariant()) switch
    {
        "lge" or "lg" => ["com.lge.", "com.lg."],
        "samsung" => ["com.samsung.", "com.sec."],
        "xiaomi" or "redmi" or "poco" => ["com.miui.", "com.xiaomi.", "com.mi."],
        "huawei" or "honor" => ["com.huawei.", "com.hihonor.", "com.honor."],
        "motorola" or "moto" => ["com.motorola.", "com.moto."],
        "oneplus" => ["com.oneplus.", "net.oneplus."],
        "oppo" => ["com.oppo.", "com.coloros."],
        "vivo" => ["com.vivo.", "com.bbk."],
        "realme" => ["com.realme.", "com.oppo."],
        "sony" => ["com.sonymobile.", "com.sony."],
        "asus" => ["com.asus."],
        "google" => ["com.google.android.apps."],
        null or "" => [],
        var m => [$"com.{m}."]
    };

    private async Task RunAsync(Func<Task> body)
    {
        await _gate.WaitAsync();
        IsBusy = true;
        try
        {
            await body();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
        }
    }

    private static AppState StateAfter(ChangeAction action) => action switch
    {
        ChangeAction.UninstallForUser => AppState.UninstalledForUser,
        ChangeAction.Reinstall => AppState.Enabled,
        ChangeAction.Disable => AppState.Disabled,
        ChangeAction.Enable => AppState.Enabled,
        _ => AppState.Unknown
    };

    private static bool IsReversible(ChangeAction action) => action is
        ChangeAction.UninstallForUser or ChangeAction.Reinstall or ChangeAction.Disable or ChangeAction.Enable;

    private static string Gib(long bytes) => $"{bytes / 1024d / 1024d / 1024d:0.0} GiB";
}
