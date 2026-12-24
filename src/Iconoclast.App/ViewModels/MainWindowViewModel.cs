using System.Globalization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.App.Settings;
using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Ios;
using Iconoclast.Application.Messaging;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Messaging;

namespace Iconoclast.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private readonly AppAppearanceLoader _appearance;

    // Serializes device operations: selecting a device loads apps while RefreshDevices
    // is still running, so instead of dropping overlapping calls we queue them.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IAdbSetup _adbSetup;

    // Without adb nothing works, so the device row offers to fetch it from Google instead.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNoPhone))]
    private bool _isAdbMissing;

    [ObservableProperty] private bool _isDownloadingAdb;
    [ObservableProperty] private string _adbDownloadText = "";

    public string AdbTermsUrl => _adbSetup.TermsUrl;
    public bool ShowNoPhone => !HasDevices && !IsAdbMissing;

    [RelayCommand]
    private async Task DownloadAdbAsync()
    {
        IsDownloadingAdb = true;
        try
        {
            var progress = new Progress<double>(f => AdbDownloadText = $"Downloading adb from Google… {f:P0}");
            await _adbSetup.InstallAsync(progress);
            IsAdbMissing = false;
            await RefreshDevicesCommand.ExecuteAsync(null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsDownloadingAdb = false;
            AdbDownloadText = "";
        }
    }

    public MainWindowViewModel(DeviceManager manager, IAdbSetup adbSetup, IScrcpySetup scrcpySetup, IIosDeviceService ios)
    {
        Iphone = new IphoneViewModel(ios) { AfterSetUp = () => RefreshDevicesCommand.ExecuteAsync(null) };
        Wifi = new WifiViewModel(manager)
        {
            RunQueued = RunAsync,
            ShowDevice = ShowDeviceAsync,
            ReportStatus = status => StatusMessage = status
        };
        // Details are read-only and per row, so they load outside the device-operation queue:
        // moving the highlight should never wait behind a long batch action.
        AppList.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppListViewModel.SelectedApp))
                ShowDetailsOfSelection();
        };
        _manager = manager;
        _adbSetup = adbSetup;
        _isAdbMissing = !adbSetup.IsAdbAvailable;
        _appearance = new AppAppearanceLoader(manager);
        Details = new AppDetailsViewModel(manager)
        {
            PermissionToggler = permission => Details!.App is { } row ? TogglePermissionAsync(row, permission) : Task.CompletedTask,
            ForceStopper = ForceStopSelectedAsync
        };
        Privacy = new PrivacyViewModel(manager) { PermissionToggler = TogglePermissionAsync };
        Install = new ApkInstallViewModel(manager) { Installer = InstallPendingAsync };
        Security = new SecurityViewModel(manager)
        {
            AppOpener = OpenInApps,
            AfterChange = () => { History.SetDevice(SelectedDevice?.Serial); return Task.CompletedTask; }
        };
        Devices.CollectionChanged += (_, _) => NotifyDeviceListChanged();
        Messages = new MessagesViewModel(manager) { SerialProvider = () => SelectedDevice?.Serial };
        Backup = new BackupViewModel(manager);
        BatteryUse = new BatteryUseViewModel(manager) { AppOpener = OpenInApps };
        DataUse = new DataUseViewModel(manager) { AppOpener = OpenInApps, BackgroundDataSetter = SetBackgroundDataAsync };
        UnusedApps = new UnusedAppsViewModel(manager) { AppOpener = OpenInApps, Disabler = DisableUnusedAsync };
        MemoryUse = new MemoryUseViewModel(manager) { AppOpener = OpenInApps, Stopper = StopFromMemoryAsync };
        Files = new FilesViewModel(manager);
        Cleanup = new CleanupViewModel(manager);
        Photos = new PhotosViewModel(manager)
        {
            AfterChange = () => { History.SetDevice(SelectedDevice?.Serial); return Task.CompletedTask; }
        };
        Screen = new ScreenViewModel(manager, scrcpySetup);
        Console = new ConsoleViewModel(manager);
        Logcat = new LogcatViewModel(manager);
        History = new HistoryViewModel(manager)
        {
            AfterUndo = AfterUndoAsync,
            AppNameOf = AppNameOf
        };
        _statusMessage = "Connect a phone with USB debugging enabled and click “Refresh”.";
        _ = RefreshDevicesCommand.ExecuteAsync(null);
    }

    public ObservableCollection<Device> Devices { get; } = [];

    // An undone change may be to the apps or to the contacts; whichever view is already showing
    // phone data is read again.
    private async Task AfterUndoAsync()
    {
        if (SelectedDevice is not { } device)
            return;
        await LoadAppsCoreAsync(device.Serial);
        await Photos.ReloadAsync();
        if (Messages.Browser.ContactsLoaded)
            await Messages.Browser.LoadContactsAsync(device.Serial);
    }

    // An empty device list would still open as a blank drop-down; it is disabled and says why instead.
    public bool HasDevices => Devices.Count > 0;
    public AppListViewModel AppList { get; } = new();
    public WifiViewModel Wifi { get; }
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
    public CleanupViewModel Cleanup { get; }

    // The Files tab shows either the folder browser or "Free up space".
    [ObservableProperty] private bool _isCleanupMode;

    // Measuring storage walks the whole card, so it waits until the view is first opened.
    partial void OnIsCleanupModeChanged(bool value)
    {
        if (value && !Cleanup.HasScanned)
            _ = Cleanup.ScanAsync();
    }
    public PhotosViewModel Photos { get; }
    public ScreenViewModel Screen { get; }
    public ConsoleViewModel Console { get; }
    public LogcatViewModel Logcat { get; }
    public HistoryViewModel History { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WifiButtonText))]
    private Device? _selectedDevice;

    [ObservableProperty] private int _packageCount;

    public AppDetailsViewModel Details { get; }
    public PrivacyViewModel Privacy { get; }
    public ApkInstallViewModel Install { get; }
    public SecurityViewModel Security { get; }
    public MessagesViewModel Messages { get; }
    public BackupViewModel Backup { get; }
    public BatteryUseViewModel BatteryUse { get; }
    public DataUseViewModel DataUse { get; }
    public UnusedAppsViewModel UnusedApps { get; }
    public MemoryUseViewModel MemoryUse { get; }

    // Bound to the tab strip, so other tabs can send the user to an app in the Apps tab.
    [ObservableProperty] private int _selectedTabIndex;
    private const int AppsTabIndex = 1;

    public IphoneViewModel Iphone { get; }

    // An iPhone fills the Dashboard and Apps views; the other tabs need adb and are hidden for it.
    public bool IsIphone => SelectedDevice?.IsIphone == true;
    public bool IsAndroidView => !IsIphone;
    public bool HasAndroidPhone => SelectedDevice is { IsIphone: false };

    // A closed panel skips the dumpsys round trips; reopening it loads the current row.
    partial void OnShowDetailsChanged(bool value) => ShowDetailsOfSelection();

    private void OpenInApps(AppRowViewModel app)
    {
        AppList.Reveal(app.PackageName);
        ShowDetails = true;
        SelectedTabIndex = AppsTabIndex;
    }

    [RelayCommand]
    private Task ScanSecurityAsync() =>
        SelectedDevice is { } device ? Security.ScanAsync(device.Serial, AppList.All.ToList()) : Task.CompletedTask;

    [RelayCommand]
    private Task RefreshDataUseAsync() =>
        SelectedDevice is { } device ? DataUse.LoadAsync(device.Serial, AppList.All.ToList()) : Task.CompletedTask;

    private Task SetBackgroundDataAsync(AppRowViewModel row, bool restricted) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;

        var record = await _manager.SetBackgroundDataAsync(device.Serial, row.ToModel(), restricted);
        StatusMessage = record.Succeeded
            ? $"{(restricted ? "Restricted" : "Allowed")} background data for {row.DisplayName}. Undo it from History."
            : $"Could not change background data for {row.DisplayName}: {record.Detail}";

        History.SetDevice(device.Serial);
        await DataUse.LoadAsync(device.Serial, AppList.All.ToList());
    });

    [RelayCommand]
    private Task RefreshUnusedAppsAsync() =>
        SelectedDevice is { } device ? UnusedApps.LoadAsync(device.Serial, AppList.All.ToList()) : Task.CompletedTask;

    [RelayCommand]
    private Task CheckMemoryUseAsync() =>
        SelectedDevice is { } device ? MemoryUse.LoadAsync(device.Serial, AppList.All.ToList()) : Task.CompletedTask;

    private async Task StopFromMemoryAsync(AppRowViewModel row)
    {
        if (SelectedDevice is not { } device)
            return;

        await RunAsync(async () =>
        {
            await _manager.ForceStopAsync(device.Serial, row.PackageName);
            StatusMessage = $"Stopped {row.DisplayName}. It starts again when opened, or when Android wakes it.";
        });
        // Measured again outside the device queue, since that takes seconds on a slow phone.
        await MemoryUse.LoadAsync(device.Serial, AppList.All.ToList());
    }

    private Task DisableUnusedAsync(AppRowViewModel row) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;

        var record = await _manager.ApplyAsync(device.Serial, row.ToModel(), ChangeAction.Disable);
        History.SetDevice(device.Serial);
        // The app list, and every card built from it, now has to show the app as disabled. Reloading
        // sets its own status, so the outcome is reported after it.
        await LoadAppsCoreAsync(device.Serial);
        StatusMessage = record.Succeeded
            ? $"Disabled {row.DisplayName}. Undo it from History or enable it in the Apps tab."
            : $"Could not disable {row.DisplayName}: {record.Detail}";
    });

    [RelayCommand]
    private Task RefreshBatteryUseAsync() =>
        SelectedDevice is { } device ? BatteryUse.LoadAsync(device.Serial, AppList.All.ToList()) : Task.CompletedTask;

    [RelayCommand]
    private Task ReloadMessageBrowserAsync() =>
        SelectedDevice is not { } device ? Task.CompletedTask
        : Messages.IsTextsMode ? Messages.Browser.LoadTextsAsync(device.Serial)
        : Messages.Browser.LoadContactsAsync(device.Serial);

    // The other connected phones, offered as sources for copying contacts onto the selected one.
    // Contacts are copied over adb, so only other Android phones qualify.
    public IEnumerable<Device> OtherDevices => Devices.Where(d => d.Serial != SelectedDevice?.Serial && !d.IsIphone);
    public bool HasOtherDevices => OtherDevices.Any();

    [RelayCommand]
    private async Task SaveNewContactAsync()
    {
        var browser = Messages.Browser;
        var name = browser.NewName.Trim();
        var number = browser.NewNumber.Trim();
        if (name.Length == 0 || !number.Any(char.IsAsciiDigit))
        {
            StatusMessage = "Enter a name and a phone number.";
            return;
        }
        if (browser.OwnerOf(number) is { } owner)
        {
            StatusMessage = $"This number is already saved as {owner}.";
            return;
        }

        await AddContactsAsync([new NewContact(name, [number])]);
        browser.ToggleAddFormCommand.Execute(null);
    }

    [RelayCommand]
    private async Task CopyContactsFromAsync(Device source)
    {
        try
        {
            StatusMessage = $"Reading contacts on {source.DisplayName}…";
            if (await _manager.GetContactsAsync(source.Serial) is not { } contacts)
            {
                StatusMessage = $"{source.DisplayName} does not let the computer read its contacts.";
                return;
            }
            Messages.Browser.OfferImport(contacts, source.DisplayName);
            StatusMessage = Messages.Browser.ImportSummary;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not read contacts on {source.DisplayName}: {ex.Message}";
        }
    }

    public async Task ImportVCardAsync(string path)
    {
        try
        {
            var contacts = ContactImport.ReadVCard(await File.ReadAllTextAsync(path));
            if (contacts.Count == 0)
            {
                StatusMessage = "That file has no contacts with a phone number.";
                return;
            }
            Messages.Browser.OfferImport(contacts, Path.GetFileName(path));
            StatusMessage = Messages.Browser.ImportSummary;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Could not read the file: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ConfirmImportAsync()
    {
        var contacts = Messages.Browser.PendingImport;
        Messages.Browser.CancelImportCommand.Execute(null);
        if (contacts.Count > 0)
            await AddContactsAsync(contacts);
    }

    private async Task AddContactsAsync(IReadOnlyList<NewContact> contacts)
    {
        if (SelectedDevice is not { } device)
            return;

        var browser = Messages.Browser;
        browser.BusyText = "Saving contacts to the phone…";
        browser.IsBusy = true;
        try
        {
            var progress = new Progress<int>(done => StatusMessage = $"Adding contacts… {done} of {contacts.Count}");
            var record = await _manager.AddContactsAsync(device.Serial, contacts, progress);
            History.SetDevice(device.Serial);
            await browser.LoadContactsAsync(device.Serial);
            // Set last: Progress<T> posts its reports late and would overwrite this.
            await Task.Yield();
            StatusMessage = (record.Succeeded, record.Detail) switch
            {
                (true, null) => $"Added {(contacts.Count == 1 ? contacts[0].Name : $"{contacts.Count} contacts")}. Undo it from History.",
                (true, { } detail) => $"{detail}. The ones added can be undone from History.",
                (false, var detail) => $"Could not add contacts: {detail}"
            };
        }
        finally
        {
            browser.IsBusy = false;
        }
    }

    [RelayCommand]
    private Task ScanMessagesAsync() =>
        SelectedDevice is { } device ? Messages.ScanAsync(device.Serial) : Task.CompletedTask;

    private void ShowDetailsOfSelection() =>
        _ = Details.ShowAsync(SelectedDevice?.Serial ?? "", SelectedDevice is null || !ShowDetails ? null : AppList.SelectedApp);

    [RelayCommand]
    private void CloseDetails() => ShowDetails = false;

    public void ApplySettings(UserSettings settings)
    {
        AppList.ShowSystem = settings.ShowSystem;
        AppList.ShowUser = settings.ShowUser;
        AppList.BrandOnly = settings.BrandOnly;
        ShowDetails = settings.ShowDetails;
        Wifi.LoadEndpoints(settings.WifiEndpoints);
    }

    public UserSettings CaptureSettings(UserSettings window) => window with
    {
        ShowSystem = AppList.ShowSystem,
        ShowUser = AppList.ShowUser,
        BrandOnly = AppList.BrandOnly,
        ShowDetails = ShowDetails,
        WifiEndpoints = Wifi.Endpoints.ToList()
    };

    public string WifiButtonText => WifiViewModel.ToggleText(SelectedDevice);

    [ObservableProperty] private bool _showDetails = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isLoadingApps;
    [ObservableProperty] private bool _isLoadingDiagnostics;
    [ObservableProperty] private string _statusMessage;
    [ObservableProperty] private string _batterySummary = "—";
    [ObservableProperty] private string _storageSummary = "—";
    [ObservableProperty] private string _memorySummary = "—";
    [ObservableProperty] private string _deviceSpec = "No device";
    [ObservableProperty] private double _memoryPercent;
    [ObservableProperty] private double _storagePercent;
    [ObservableProperty] private double _batteryPercent;
    [ObservableProperty] private bool _hasDevice;

    partial void OnSelectedDeviceChanged(Device? value)
    {
        NotifyDeviceListChanged();
        OnPropertyChanged(nameof(IsIphone));
        OnPropertyChanged(nameof(IsAndroidView));
        OnPropertyChanged(nameof(HasAndroidPhone));
        AppList.Manufacturer = value?.Manufacturer;
        if (value is { IsIphone: true } iphone)
        {
            // The tab in view may be one an iPhone does not have.
            if (SelectedTabIndex > AppsTabIndex)
                SelectedTabIndex = 0;
            StatusMessage = "iPhone: read without changing anything. The other tabs need Android's debugging tools, which iOS does not have.";
            _ = Iphone.LoadAsync(iphone.Serial);
        }
        else
        {
            Iphone.Clear();
        }
        _ = LoadSelectedDeviceAsync();
    }

    private void NotifyDeviceListChanged()
    {
        OnPropertyChanged(nameof(HasDevices));
        OnPropertyChanged(nameof(ShowNoPhone));
        OnPropertyChanged(nameof(OtherDevices));
        OnPropertyChanged(nameof(HasOtherDevices));
    }

    [RelayCommand]
    private Task RefreshDevicesAsync() => RunAsync(async () =>
    {
        // adb may have been installed by hand since the last look.
        IsAdbMissing = !_adbSetup.IsAdbAvailable;
        if (IsAdbMissing)
        {
            StatusMessage = "Iconoclast talks to phones through adb, Google's Android debugging tool. Download it above.";
            return;
        }

        var devices = await _manager.GetDevicesAsync();
        var (reconnected, unreachable) = await Wifi.ReconnectAsync(devices);
        if (reconnected.Count > 0)
            devices = await _manager.GetDevicesAsync();
        var previous = SelectedDevice?.Serial;
        Devices.Clear();
        foreach (var d in devices.Concat(await Iphone.GetDevicesAsync()))
            Devices.Add(d);

        // Refresh keeps the phone being looked at. Setting SelectedDevice triggers
        // LoadSelectedDeviceAsync, which joins the queue.
        SelectedDevice = Devices.FirstOrDefault(d => d.Serial == previous)
                         ?? Devices.FirstOrDefault(d => d.State == DeviceConnectionState.Online)
                         ?? Devices.FirstOrDefault();

        StatusMessage = (Devices.Count, reconnected.Count, unreachable.Count) switch
        {
            (0, _, > 0) => $"No devices detected. {string.Join(", ", unreachable)} did not answer over Wi-Fi: "
                           + "check the phone is awake and on this PC's network. After a restart it needs the cable once more, or Wi-Fi pairing.",
            (0, _, _) => "No devices detected. Check the cable and USB debugging authorization.",
            (_, > 0, _) => $"Reconnected over Wi-Fi to {string.Join(", ", reconnected)}.",
            (1, _, _) => $"Device detected: {Devices[0].DisplayName}.",
            _ => $"Detected {Devices.Count} devices."
        };
    });

    // Reloads the device list, then selects `serial`; with none given, the first phone online.
    private async Task ShowDeviceAsync(string? serial)
    {
        var previous = SelectedDevice?.Serial;
        var devices = await _manager.GetDevicesAsync();
        Devices.Clear();
        foreach (var d in devices.Concat(await Iphone.GetDevicesAsync()))
            Devices.Add(d);
        SelectedDevice = serial is null
            ? Devices.FirstOrDefault(d => d.State == DeviceConnectionState.Online) ?? Devices.FirstOrDefault()
            : Devices.FirstOrDefault(d => d.Serial == serial) ?? Devices.FirstOrDefault(d => d.Serial == previous);
    }

    [RelayCommand]
    private Task RefreshDiagnosticsAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is { } device)
            await LoadDiagnosticsCoreAsync(device.Serial);
    });

    public Task StartBackupAsync(string root) =>
        SelectedDevice is { } device
            ? Backup.RunAsync(device.Serial, device.DisplayName, AppList.All.ToList(), root)
            : Task.CompletedTask;

    public async Task RestorePhotosAsync(string folder)
    {
        if (SelectedDevice is not { } device)
            return;
        if (await Backup.RestorePhotosAsync(device.Serial, folder) && SelectedDevice?.Serial == device.Serial)
            History.SetDevice(device.Serial);
    }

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
        // Nothing is ever changed on an iPhone, so there is nothing to undo there.
        if (SelectedDevice is not { IsIphone: false } device)
            return;

        var history = await _manager.GetHistoryAsync(device.Serial);
        var last = history.FirstOrDefault(r => r.Succeeded && !r.Reverted && r.Action.IsReversible());
        if (last is null)
        {
            StatusMessage = "Nothing to undo.";
            return;
        }

        await _manager.UndoAsync(device.Serial, last);
        await AfterUndoAsync();
        History.SetDevice(device.Serial);
        StatusMessage = $"Undone: {ChangeActionToTextConverter.Text(last.Action)}, {AppNameOf(last.PackageName) ?? last.PackageName}.";
    });

    private Task ApplyToSelectedAsync(ChangeAction action, string verb) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
        {
            StatusMessage = "Select a device first.";
            return;
        }

        var picked = AppList.Targets();
        if (picked.Count == 0)
        {
            StatusMessage = "Select an app (or tick several) first.";
            return;
        }

        // Without its APK there is nothing to restore, disable or remove; pm would only fail.
        var targets = picked.Where(r => r.State != AppState.ApkMissing).ToList();
        if (targets.Count == 0)
        {
            StatusMessage = picked.Count == 1
                ? $"{picked[0].DisplayName}: its APK is not on the phone (e.g. on a removed SD card), so there is nothing to change."
                : "None of these apps has its APK on the phone, so there is nothing to change.";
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

    private string? AppNameOf(string packageName) => AppList.Find(packageName)?.DisplayName;

    private Task ForceStopSelectedAsync() => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device || Details.App is not { } row)
            return;

        await _manager.ForceStopAsync(device.Serial, row.PackageName);
        StatusMessage = $"Stopped {row.DisplayName}. It starts again the next time it is opened.";
        await Details.ShowAsync(device.Serial, row);
    });

    // Shared by the details panel and the Privacy tab, so both log the change and both refresh.
    private Task TogglePermissionAsync(AppRowViewModel row, AppPermission permission) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;

        var grant = !permission.Granted;
        var record = await _manager.SetPermissionAsync(device.Serial, row.ToModel(), permission.Name, grant);
        StatusMessage = record.Succeeded
            ? $"{(grant ? "Granted" : "Revoked")} {permission.ShortName} for {row.DisplayName}. Undo it from History."
            : $"Could not change {permission.ShortName}: {record.Detail}";

        History.SetDevice(device.Serial);
        if (Details.App == row)
            await Details.ShowAsync(device.Serial, row);
        await Privacy.LoadAsync(device.Serial, AppList.All.ToList());
    });

    [RelayCommand]
    private Task RefreshPrivacyAsync() =>
        SelectedDevice is { } device ? Privacy.LoadAsync(device.Serial, AppList.All.ToList()) : Task.CompletedTask;

    // Called by the view once the user has picked a folder. Worth doing before removing an app
    // the phone cannot reinstall by itself (e.g. one that came from an APK file).
    public Task BackupApksToAsync(string localDirectory) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device)
            return;
        var targets = AppList.Targets();
        if (targets.Count == 0)
        {
            StatusMessage = "Select an app (or tick several) to back up.";
            return;
        }

        int saved = 0, files = 0, failed = 0;
        foreach (var row in targets)
        {
            StatusMessage = $"Backing up {row.DisplayName} ({saved + failed + 1}/{targets.Count})…";
            try
            {
                var written = await _manager.BackupApkAsync(device.Serial, row.PackageName, localDirectory);
                if (written.Count == 0)
                {
                    failed++;
                    continue;
                }
                saved++;
                files += written.Count;
            }
            catch (Exception) when (targets.Count > 1)
            {
                // In a batch one unreadable APK should not abort the rest; a single app reports why.
                failed++;
            }
        }

        StatusMessage = failed == 0
            ? $"Backed up {saved} app(s), {files} APK file(s), to {localDirectory}."
            : $"Backed up {saved} app(s) to {localDirectory}; {failed} could not be copied (no APK on the phone or no access).";
    });

    // Files dropped on the window or picked with Install APK…: checked and described, then
    // installed only once the user confirms in the bar above the list.
    public void PrepareInstall(IEnumerable<string> paths)
    {
        SelectedTabIndex = AppsTabIndex;
        if (SelectedDevice is null)
        {
            StatusMessage = "Connect a phone to install an APK.";
            return;
        }

        var problem = Install.Prepare(paths,
            AppList.Find);
        StatusMessage = problem ?? "Check the app in the bar above the list and confirm to install it.";
    }

    private Task InstallPendingAsync(ApkInstallViewModel pending) => RunAsync(async () =>
    {
        if (SelectedDevice is not { } device || pending.Apk is not { } apk)
            return;

        var name = apk.Label ?? apk.PackageName;
        StatusMessage = $"Installing {name}…";
        var record = await _manager.InstallAsync(device.Serial, apk, pending.Files, pending.Existing?.ToModel());
        pending.CancelCommand.Execute(null);

        History.SetDevice(device.Serial);
        if (!record.Succeeded)
        {
            StatusMessage = $"Could not install {name}: {record.Detail}";
            return;
        }

        await LoadAppsCoreAsync(device.Serial);
        AppList.SearchText = apk.PackageName;
        StatusMessage = record.Action == ChangeAction.Install
            ? $"Installed {name}. Undo it from History to uninstall."
            : $"Updated {name}.";
    });

    public string? ExportSelection()
    {
        var packages = AppList.Ticked().Select(r => r.PackageName).ToList();
        if (packages.Count == 0)
        {
            StatusMessage = "Tick the apps to export first.";
            return null;
        }
        StatusMessage = $"Exported {packages.Count} ticked apps.";
        return SelectionFile.Write(packages, SelectedDevice?.DisplayName);
    }

    public void ImportSelection(string json)
    {
        IReadOnlyList<string> packages;
        try
        {
            packages = SelectionFile.Read(json);
        }
        catch (FormatException ex)
        {
            StatusMessage = ex.Message;
            return;
        }

        var wanted = packages.ToHashSet(StringComparer.Ordinal);
        AppList.Tick(app => wanted.Contains(app.PackageName));

        var ticked = AppList.TickedCount;
        var missing = wanted.Count - ticked;
        StatusMessage = missing == 0
            ? $"Ticked {ticked} apps from the file. Review, then pick an action."
            : $"Ticked {ticked} apps from the file; {missing} are not on this phone.";
    }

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

        AppList.Tick(app => tiers.Contains(app.Risk));
        StatusMessage = AppList.TickedCount == 0
            ? "Selection cleared."
            : $"Selected {AppList.TickedCount} apps ({profile}). Review, then pick an action.";
    }

    private Task LoadSelectedDeviceAsync() => RunAsync(async () =>
    {
        // An iPhone is read by Iphone; what adb showed for the previous phone is cleared.
        if (SelectedDevice is not { IsIphone: false } device)
        {
            AppList.Clear();
            PackageCount = 0;
            Privacy.Clear();
            Security.Clear();
            Messages.Clear();
            BatteryUse.Clear();
            DataUse.Clear();
            UnusedApps.Clear();
            MemoryUse.Clear();
            BatterySummary = "—";
            StorageSummary = "—";
            MemorySummary = "—";
            DeviceSpec = "No device";
            MemoryPercent = StoragePercent = BatteryPercent = 0;
            HasDevice = false;
            Specs.Clear();
            SpecGroups.Clear();
            Files.SetDevice(null);
            Cleanup.SetDevice(null);
            Photos.SetDevice(null);
            Screen.SetDevice(null);
            Console.SetDevice(null);
            Logcat.SetDevice(null);
            History.SetDevice(null);
            if (SelectedDevice is { IsIphone: true } iphone)
                DeviceSpec = $"{iphone.DisplayName} · iOS {iphone.IosVersion ?? "?"}";
            return;
        }

        // An offline or unauthorized phone reports no version, which would read "Android ? (SDK )".
        DeviceSpec = device.SdkLevel is { } sdk
            ? $"{device.DisplayName} · Android {device.AndroidVersion} (SDK {sdk})"
            : $"{device.DisplayName} · {ConnectionStateToTextConverter.Text(device)}";
        // Show the hero as soon as the device is known; it binds to the Device fields, not the
        // slower specification load, so it should not wait for RebuildSpecGroups.
        HasDevice = true;

        Files.SetDevice(device.Serial);
        Cleanup.SetDevice(device.Serial);
        if (IsCleanupMode)
            _ = Cleanup.ScanAsync();
        Photos.SetDevice(device.Serial);
        Screen.SetDevice(device.Serial);
        Console.SetDevice(device.Serial);
        Logcat.SetDevice(device.Serial);
        History.SetDevice(device.Serial);
        // Another phone's texts and contacts must never stay on screen under this one's name.
        Messages.Clear();
        if (Messages.IsContactsMode)
            _ = Messages.Browser.LoadContactsAsync(device.Serial);
        else if (Messages.IsTextsMode)
            _ = Messages.Browser.LoadTextsAsync(device.Serial);

        // Gauges and specs come after the app list, which takes seconds on a slow phone; the
        // Dashboard shows it is loading from the start rather than sitting at 0%.
        IsLoadingDiagnostics = true;
        try
        {
            await LoadAppsCoreAsync(device.Serial);
            await LoadDiagnosticsCoreAsync(device.Serial);
        }
        finally
        {
            IsLoadingDiagnostics = false;
        }
    });

    // *Core — no semaphore; called only from within RunAsync, which already holds the queue.
    private async Task LoadAppsCoreAsync(string serial)
    {
        IReadOnlyList<InstalledApp> apps;
        IsLoadingApps = true;
        try
        {
            apps = await _manager.GetAppsAsync(serial);
        }
        finally
        {
            IsLoadingApps = false;
        }
        _appearance.Reset();
        AppList.Load(apps);
        PackageCount = AppList.All.Count;
        StatusMessage = $"Loaded {PackageCount} packages.";
        _ = _appearance.PrefetchAsync(serial, AppList.All.ToList());
        _ = Privacy.LoadAsync(serial, AppList.All.ToList());
        _ = Security.ScanAsync(serial, AppList.All.ToList());
        _ = BatteryUse.LoadAsync(serial, AppList.All.ToList());
        _ = DataUse.LoadAsync(serial, AppList.All.ToList());
        _ = UnusedApps.LoadAsync(serial, AppList.All.ToList());
    }

    private async Task LoadDiagnosticsCoreAsync(string serial)
    {
        IsLoadingDiagnostics = true;
        try
        {
            await ReadDiagnosticsAsync(serial);
        }
        finally
        {
            IsLoadingDiagnostics = false;
        }
    }

    private async Task ReadDiagnosticsAsync(string serial)
    {
        var battery = await _manager.GetBatteryAsync(serial);
        var storage = await _manager.GetStorageAsync(serial);
        var memory = await _manager.GetMemoryAsync(serial);

        var temp = battery.TemperatureCelsius is { } c
            ? string.Create(CultureInfo.InvariantCulture, $", {c:0.0} °C") : string.Empty;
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
            : memory.TotalBytes is { } size ? $"{Gib(size)} in total" : "no data";
        MemoryPercent = (memory.UsedFraction ?? 0) * 100;

        var specs = await _manager.GetSpecificationAsync(serial);
        Specs.Clear();
        foreach (var spec in specs)
            Specs.Add(spec);
        RebuildSpecGroups();
    }

    // Called by the view as each grid row is realized, so visible rows jump the background queue.
    public void RequestAppAppearance(AppRowViewModel row)
    {
        if (SelectedDevice is { } device)
            _appearance.Request(device.Serial, row);
    }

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

    private static string Gib(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024d / 1024d / 1024d:0.0} GiB");
}
