using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Ios;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Ios;

namespace Iconoclast.App.ViewModels;

// What Iconoclast shows for an iPhone picked in the device list: the Dashboard and Apps views
// switch to it. Nothing here changes the phone.
public sealed partial class IphoneViewModel : ObservableObject
{
    private readonly IIosDeviceService _ios;
    private readonly List<IphoneAppRowViewModel> _allApps = [];
    private string? _udid;

    public IphoneViewModel(IIosDeviceService ios) => _ios = ios;

    public ObservableCollection<IphoneAppRowViewModel> Apps { get; } = [];
    public ObservableCollection<IphoneReportRowViewModel> Reports { get; } = [];

    // Run after iPhone support is set up, so the device list picks the iPhone up.
    public Func<Task>? AfterSetUp { get; set; }

    [ObservableProperty] private IosSetupParts _missingParts;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isSettingUp;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private string? _setupStatus;
    [ObservableProperty] private string _searchText = "";

    [ObservableProperty] private IosOverview? _overview;
    [ObservableProperty] private string _storageText = "";
    [ObservableProperty] private double _storageFraction;
    [ObservableProperty] private string _capacityText = "";
    [ObservableProperty] private string _batteryDetails = "";
    [ObservableProperty] private string _batteryVerdict = "";
    [ObservableProperty] private bool _batteryNeedsService;
    [ObservableProperty] private string _appsSummary = "";
    [ObservableProperty] private string _reportsSummary = "";

    public bool ShowSetupOffer => MissingParts != IosSetupParts.None;

    // Only an older pymobiledevice3: the phone is still read with it, and the update is offered
    // beside it rather than in place of it.
    public bool NeedsUpdateOnly => MissingParts == IosSetupParts.LibraryUpdate;
    public string SetupTitle => NeedsUpdateOnly ? "Update iPhone support" : "Have an iPhone?";
    public string SetupButtonText => NeedsUpdateOnly ? "Update iPhone support" : "Set up iPhone support";
    public bool HasOverview => Overview is not null;

    // Says what the setup button will download, so nothing is fetched the user was not told about.
    public string SetupDescription
    {
        get
        {
            var steps = new List<string>();
            if (MissingParts.HasFlag(IosSetupParts.Library))
                steps.Add("pymobiledevice3, an open-source tool from the Python Package Index, with a Python of its own "
                          + "(about 300 MB in Iconoclast's folder; a Python you may have is left as it is)");
            if (MissingParts.HasFlag(IosSetupParts.LibraryUpdate))
                steps.Add("the newer pymobiledevice3 this version of Iconoclast is made for, into the folder it already has "
                          + "(a few MB; the current one keeps working until then)");
            if (MissingParts.HasFlag(IosSetupParts.AppleDriver))
                steps.Add("Apple's iPhone USB driver, taken out of Apple's iTunes installer from apple.com without installing "
                          + "iTunes (a 200 MB download; Windows asks once for permission)");
            return "Iconoclast can read an iPhone's battery health, storage, apps, crashes and restarts, without changing "
                   + "anything. Setting it up downloads " + string.Join(", and ", steps) + ".";
        }
    }

    partial void OnMissingPartsChanged(IosSetupParts value)
    {
        OnPropertyChanged(nameof(ShowSetupOffer));
        OnPropertyChanged(nameof(SetupDescription));
        OnPropertyChanged(nameof(NeedsUpdateOnly));
        OnPropertyChanged(nameof(SetupTitle));
        OnPropertyChanged(nameof(SetupButtonText));
    }

    partial void OnOverviewChanged(IosOverview? value) => OnPropertyChanged(nameof(HasOverview));

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    // iPhones for the shared device list. Empty when iPhone support is not set up or Apple's USB
    // service is missing: most users only have Android phones, and that is no error for them.
    public async Task<IReadOnlyList<Device>> GetDevicesAsync()
    {
        // The check probes a local port and the registry; the UI thread must not wait on them.
        MissingParts = await Task.Run(() => _ios.MissingParts);
        if ((MissingParts & (IosSetupParts.Library | IosSetupParts.AppleDriver)) != 0)
            return [];
        try
        {
            var phones = await _ios.GetDevicesAsync();
            return phones.Select(p => new Device
            {
                Serial = p.Udid,
                Manufacturer = "Apple",
                Model = p.ModelName,
                IosVersion = p.Version,
                Platform = DevicePlatform.Ios,
                State = p.Paired ? DeviceConnectionState.Online : DeviceConnectionState.Unauthorized
            }).ToList();
        }
        catch (IosException)
        {
            return [];
        }
    }

    [RelayCommand]
    private async Task SetUpAsync()
    {
        IsSettingUp = true;
        try
        {
            await _ios.SetUpAsync(new Progress<string>(step => SetupStatus = step));
            MissingParts = await Task.Run(() => _ios.MissingParts);
            if (AfterSetUp is not null)
                await AfterSetUp();
        }
        catch (IosException ex)
        {
            SetupStatus = ex.Message;
        }
        finally
        {
            IsSettingUp = false;
        }
    }

    [RelayCommand]
    private Task ReloadAsync() => _udid is { } udid ? LoadAsync(udid) : Task.CompletedTask;

    public async Task LoadAsync(string udid)
    {
        Clear();
        _udid = udid;
        IsBusy = true;
        Message = "Reading the iPhone. Unlock it and tap Trust if it asks whether to trust this computer…";
        try
        {
            var overview = await _ios.GetOverviewAsync(udid);
            if (_udid != udid)
                return;
            ShowOverview(overview);
            Message = "Reading the apps; the phone works out their sizes, which takes a few seconds…";

            var appsTask = _ios.GetAppsAsync(udid);
            var reportsTask = _ios.GetCrashReportNamesAsync(udid);
            var apps = await appsTask;
            var reports = await reportsTask;
            // Another phone may have been picked meanwhile; its view must not get this one's data.
            if (_udid != udid)
                return;
            ShowApps(apps);
            ShowReports(IosCrashReports.Summarize(reports, apps, DateTime.Now.AddDays(-30)));
            Message = null;
        }
        catch (IosException ex)
        {
            if (_udid == udid)
                Message = Explain(ex);
        }
        finally
        {
            if (_udid == udid)
                IsBusy = false;
        }
    }

    private void ShowOverview(IosOverview overview)
    {
        Overview = overview;

        if (overview.Storage is { DataCapacity: { } capacity and > 0, DataAvailable: { } available })
        {
            var used = capacity - available;
            StorageFraction = (double)used / capacity;
            StorageText = $"{Gb(available)} free of {Gb(overview.Storage.Total ?? capacity)}";
        }

        var battery = overview.Battery;
        var health = IosBatteryHealth.From(battery, overview.ProductType);
        CapacityText = health.MaximumCapacity is { } c ? c.ToString("0%", CultureInfo.InvariantCulture) : "unknown";
        BatteryVerdict = health.Verdict;
        BatteryNeedsService = health.NeedsService;

        var parts = new List<string>();
        if (battery.CycleCount is { } cycles)
            parts.Add($"{cycles} charge cycles");
        if (battery.Percent is { } percent)
            parts.Add($"{percent}% now" + (battery.Charging == true ? ", charging" : ""));
        if (battery.Temperature is { } t)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{t / 100.0:0.0} °C"));
        if (battery.DesignCapacity is { } design && (battery.NominalCapacity ?? battery.RawMaxCapacity) is { } full)
            parts.Add($"holds {full} of {design} mAh");
        BatteryDetails = string.Join(" · ", parts);
    }

    private void ShowApps(IReadOnlyList<IosApp> apps)
    {
        _allApps.Clear();
        // An app from outside the App Store is the one thing here worth a second look, so it leads.
        _allApps.AddRange(apps
            .OrderByDescending(IosAppTraits.IsOutsideAppStore)
            .ThenByDescending(a => a.TotalSize)
            .Select(a => new IphoneAppRowViewModel(a)));
        var outside = _allApps.Count(a => a.IsOutsideAppStore);
        AppsSummary = $"{apps.Count} apps you installed, {Gb(apps.Sum(a => a.TotalSize))} with their data, largest first."
                      + outside switch
                      {
                          0 => "",
                          1 => " 1 did not come from the App Store and is listed on top.",
                          _ => $" {outside} did not come from the App Store and are listed on top."
                      }
                      + " iOS does not show a computer what each app was allowed, so these are what it can ask for.";
        ApplyFilter();
    }

    private void ShowReports(IosCrashSummary summary)
    {
        Reports.Clear();
        foreach (var group in summary.Groups)
            Reports.Add(new IphoneReportRowViewModel(group));

        var restarts = summary.Restarts switch
        {
            0 => "the phone never restarted on its own",
            1 => "the phone restarted on its own once",
            var n => $"the phone restarted on its own {n} times"
        };
        ReportsSummary = $"Last 30 days: {restarts}, iOS ran short of memory {summary.OutOfMemory} times, "
                         + $"{summary.Groups.Where(g => g.Kind == IosReportKind.AppCrash).Sum(g => g.Count)} app crashes. "
                         + "Only report names are read, not what is in them.";
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        Apps.Clear();
        foreach (var app in _allApps.Where(a => query.Length == 0
                     || a.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                     || a.Id.Contains(query, StringComparison.OrdinalIgnoreCase)))
            Apps.Add(app);
    }

    public void Clear()
    {
        _udid = null;
        IsBusy = false;
        Message = null;
        Overview = null;
        _allApps.Clear();
        Apps.Clear();
        Reports.Clear();
    }

    private static string Explain(IosException ex) => ex.Kind switch
    {
        IosErrorKind.NoDriver =>
            "Apple's USB service is not running. If you use Apple Devices or iTunes, open it once; "
            + "otherwise restart Windows. Then click Refresh.",
        IosErrorKind.NoDevice => "The iPhone is no longer connected. Plug it in and unlock it, then click Refresh.",
        IosErrorKind.Locked => "Unlock the iPhone, then click Refresh.",
        IosErrorKind.TrustPending or IosErrorKind.NotPaired =>
            "On the iPhone, tap Trust and enter its passcode, then click Refresh.",
        IosErrorKind.TrustDenied =>
            "The iPhone was told not to trust this computer. Unplug it, plug it in again and tap Trust.",
        _ => $"Could not read the iPhone: {ex.Message}"
    };

    // Apple counts storage in decimal units (128 GB = 128 000 000 000 bytes), so the numbers
    // match what Settings › General › iPhone Storage shows.
    internal static string Gb(long bytes) => bytes >= 1_000_000_000
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1e9:0.0} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / 1e6:0} MB");
}

public sealed class IphoneAppRowViewModel(IosApp app)
{
    public string Name => app.Name;
    public string Id => app.Id;
    public string Version => app.Version is null ? "" : $"v{app.Version}";
    public string Initial => Name.Length == 0 ? "?" : Name[..1].ToUpperInvariant();
    public IBrush AvatarBrush => AppRowViewModel.AvatarBrushFor(Id);
    public string AppSizeText => IphoneViewModel.Gb(app.AppSize ?? 0);
    public string DataSizeText => IphoneViewModel.Gb(app.DataSize ?? 0);
    public IReadOnlyList<string> CanAskFor { get; } = IosAppTraits.CanAskFor(app);
    public IReadOnlyList<string> InBackground { get; } = IosAppTraits.InBackground(app);
    public bool IsOutsideAppStore { get; } = IosAppTraits.IsOutsideAppStore(app);
    public string? SignerNote => IsOutsideAppStore
        ? $"Not from the App Store: signed by “{app.Signer}”. Make sure you know who gave you this app."
        : null;
}

public sealed class IphoneReportRowViewModel(IosReportGroup group)
{
    public string Title => group.Kind switch
    {
        IosReportKind.Restart => group.Process == "SystemMemoryReset"
            ? "The phone restarted after running out of memory"
            : "The phone restarted itself (system crash)",
        IosReportKind.OutOfMemory => "iOS ran short of memory and closed apps",
        IosReportKind.AppCrash => $"{Who} crashed",
        IosReportKind.HeavyCpu => $"{Who} used the processor heavily",
        IosReportKind.HeavyWrites => $"{Who} wrote a lot to storage",
        IosReportKind.TooManyWakeups => $"{Who} woke the phone very often",
        _ => Who
    };

    public string Explanation => group.Kind switch
    {
        IosReportKind.Restart => "One now and then happens. Several a month point to a failing update, a full storage or hardware trouble.",
        IosReportKind.OutOfMemory => "Normal in small numbers: apps in the background are closed to make room.",
        IosReportKind.AppCrash => "If it keeps happening, update the app, or delete and reinstall it.",
        IosReportKind.HeavyCpu or IosReportKind.TooManyWakeups => "This drains the battery; iOS reports it when a process goes well over its limits.",
        IosReportKind.HeavyWrites => "Wears storage slightly and costs battery; usually a cache being rewritten.",
        _ => ""
    };

    public string CountText => group.Count == 1 ? "once" : $"{group.Count} times";
    public string LatestText => $"last {group.Latest:dd.MM.yyyy HH:mm}";
    public bool IsSerious => group.Kind == IosReportKind.Restart;

    // System processes have no app to name; their process name is the best there is.
    private string Who => group.AppName ?? group.Process;
}
