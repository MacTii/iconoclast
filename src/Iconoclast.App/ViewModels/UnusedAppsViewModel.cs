using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Diagnostics;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

// "Apps you don't use" on the Dashboard: openable apps left alone for a month, with a one-click disable.
public sealed partial class UnusedAppsViewModel : ObservableObject
{
    private const int MaxRows = 15;

    private readonly DeviceManager _manager;

    public UnusedAppsViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<UnusedAppRowViewModel> Rows { get; } = [];

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _summary = "";

    public Action<AppRowViewModel>? AppOpener { get; set; }

    // Set by the owner: disabling goes through the device queue and the change log.
    public Func<AppRowViewModel, Task>? Disabler { get; set; }

    public async Task LoadAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsBusy = true;
        try
        {
            var unused = await _manager.GetUnusedAppsAsync(serial, apps.Select(a => a.ToModel()));
            var byPackage = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);

            Rows.Clear();
            foreach (var app in unused.Take(MaxRows))
                if (byPackage.TryGetValue(app.App.PackageName, out var row))
                    Rows.Add(new UnusedAppRowViewModel(app, row));

            var more = unused.Count > MaxRows ? $" The {MaxRows} left alone longest are shown." : "";
            Summary = unused.Count == 0
                ? "Every app you can open was used in the last 30 days."
                : $"{unused.Count} {(unused.Count == 1 ? "app was" : "apps were")} not opened for a month or more.{more} "
                  + "Time is counted while the phone is on. Disabling stops an app and hides it; enable it again from History.";
        }
        catch (Exception ex)
        {
            Rows.Clear();
            Summary = $"App usage is not available: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Clear()
    {
        Rows.Clear();
        Summary = "";
    }

    [RelayCommand]
    private void OpenApp(UnusedAppRowViewModel row) => AppOpener?.Invoke(row.App);

    [RelayCommand]
    private Task DisableAsync(UnusedAppRowViewModel row) => Disabler?.Invoke(row.App) ?? Task.CompletedTask;
}

public sealed class UnusedAppRowViewModel(UnusedApp unused, AppRowViewModel app)
{
    public AppRowViewModel App { get; } = app;

    public string Name => App.DisplayName;
    public string Detail => App.PackageName;
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    public string UnusedFor => unused switch
    {
        { NoUseOnRecord: true, InstallDateKnown: false } => "No use on record",
        { NoUseOnRecord: true } => $"No use on record; installed {Format(unused.Unused)} ago",
        _ => $"Not used for {Format(unused.Unused)}"
    };

    private static string Format(TimeSpan span) => span.TotalDays switch
    {
        < 60 => string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalDays} days"),
        < 730 => string.Create(CultureInfo.InvariantCulture, $"{(int)(span.TotalDays / 30)} months"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{(int)(span.TotalDays / 365)} years")
    };
}
