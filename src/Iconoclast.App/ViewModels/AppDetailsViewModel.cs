using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;

namespace Iconoclast.App.ViewModels;

// The side panel for the highlighted app: version, install history and permissions.
// Read-only; loads on demand as the highlight moves, dropping answers for rows already left.
public sealed partial class AppDetailsViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private CancellationTokenSource? _loading;

    public AppDetailsViewModel(DeviceManager manager) => _manager = manager;

    [ObservableProperty] private AppRowViewModel? _app;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string _version = "—";
    [ObservableProperty] private string _sdk = "—";
    [ObservableProperty] private string _installed = "—";
    [ObservableProperty] private string _updated = "—";
    [ObservableProperty] private string _source = "—";
    [ObservableProperty] private string _storage = "—";
    [ObservableProperty] private string _memory = "—";
    [ObservableProperty] private string _permissionSummary = "";

    public ObservableCollection<AppPermission> Permissions { get; } = [];

    // Set by the owner: changing a permission goes through the device queue and the change log,
    // which this panel does not own.
    public Func<AppPermission, Task>? PermissionToggler { get; set; }

    [RelayCommand]
    private Task TogglePermissionAsync(AppPermission permission) =>
        PermissionToggler?.Invoke(permission) ?? Task.CompletedTask;

    public Func<Task>? ForceStopper { get; set; }

    [ObservableProperty] private bool _isRunning;

    [RelayCommand]
    private Task ForceStopAsync() => ForceStopper?.Invoke() ?? Task.CompletedTask;

    public bool HasApp => App is not null;

    partial void OnAppChanged(AppRowViewModel? value) => OnPropertyChanged(nameof(HasApp));

    public async Task ShowAsync(string serial, AppRowViewModel? row)
    {
        _loading?.Cancel();
        App = row;
        Clear();
        if (row is null)
            return;
        Storage = DescribeStorage(row);

        var loading = _loading = new CancellationTokenSource();
        IsLoading = true;
        try
        {
            var details = await _manager.GetAppDetailsAsync(serial, row.PackageName, loading.Token);
            if (!loading.IsCancellationRequested)
                Fill(details);
        }
        catch (OperationCanceledException)
        {
            // The highlight moved on before the answer arrived.
        }
        catch (Exception ex)
        {
            if (!loading.IsCancellationRequested)
                Error = ex.Message;
        }
        finally
        {
            if (!loading.IsCancellationRequested)
                IsLoading = false;
        }
    }

    private void Clear()
    {
        Error = null;
        Version = Sdk = Installed = Updated = Source = Storage = Memory = "—";
        IsRunning = false;
        PermissionSummary = "";
        Permissions.Clear();
    }

    private void Fill(AppDetails details)
    {
        Version = details.VersionName ?? details.VersionCode?.ToString() ?? "—";
        Sdk = details.TargetSdk is { } target
            ? $"targets {target}" + (details.MinSdk is { } min ? $", runs on {min}+" : "")
            : "—";
        Installed = FormatDate(details.FirstInstalled);
        Updated = FormatDate(details.LastUpdated);
        Source = DescribeInstaller(details.Installer);
        Memory = details.MemoryBytes is { } memory ? $"Running · {FileSizeConverter.Format(memory)}" : "Not running";
        IsRunning = details.MemoryBytes is not null;

        foreach (var permission in details.Permissions)
            Permissions.Add(permission);

        var sensitive = details.Permissions.Count(p => p.IsSensitive && p.Granted);
        PermissionSummary = details.Permissions.Count == 0
            ? "No permissions requested."
            : $"{details.Permissions.Count} requested · {sensitive} sensitive granted";
    }

    private static string DescribeStorage(AppRowViewModel row) => (row.DataBytes, row.CacheBytes) switch
    {
        (null, null) => "—",
        var (data, cache) => $"data {FileSizeConverter.Format(data ?? 0)} · cache {FileSizeConverter.Format(cache ?? 0)}"
    };

    // A first-install date of 2008/2009 is the build's epoch for preloads, not a real install.
    private static string FormatDate(DateTime? date) =>
        date is { Year: > 2009 } d ? d.ToString("yyyy-MM-dd HH:mm") : "—";

    private static string DescribeInstaller(string? installer) => installer switch
    {
        null => "Preinstalled",
        "com.android.vending" => "Google Play",
        "com.sec.android.app.samsungapps" => "Galaxy Store",
        "com.huawei.appmarket" => "AppGallery",
        "com.xiaomi.market" or "com.xiaomi.mipicks" => "Xiaomi GetApps",
        "com.amazon.venezia" => "Amazon Appstore",
        "org.fdroid.fdroid" => "F-Droid",
        "com.google.android.packageinstaller" or "com.android.packageinstaller" => "Sideloaded (APK file)",
        _ => installer
    };
}
