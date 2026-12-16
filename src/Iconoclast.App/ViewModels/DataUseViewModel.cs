using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.Application.Network;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

// "Data use, last 30 days" on the Dashboard, with Android's per-app background-data switch.
public sealed partial class DataUseViewModel : ObservableObject
{
    // Background mobile data above this, and over half the app's mobile use, is worth pointing out.
    private const long NotableBackgroundBytes = 100L * 1024 * 1024;

    private readonly DeviceManager _manager;

    public DataUseViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<DataUseRowViewModel> Rows { get; } = [];

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _summary = "";

    public Action<AppRowViewModel>? AppOpener { get; set; }

    // Set by the owner: the change goes through the device queue and the change log.
    public Func<AppRowViewModel, bool, Task>? BackgroundDataSetter { get; set; }

    public async Task LoadAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsBusy = true;
        try
        {
            var report = await _manager.GetDataUseAsync(serial, apps.Select(a => a.ToModel()));
            var byPackage = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);
            var largest = report.Rows.Count > 0 ? report.Rows.Max(r => r.TotalBytes) : 0;

            Rows.Clear();
            foreach (var row in report.Rows)
                Rows.Add(new DataUseRowViewModel(row, row.PackageName is { } p ? byPackage.GetValueOrDefault(p) : null,
                    largest, NotableBackgroundBytes));

            Summary = $"Mobile {FileSizeConverter.Format(report.MobileBytes)} · Wi-Fi {FileSizeConverter.Format(report.WifiBytes)}. "
                      + "Restricting background data keeps an app off mobile data unless it is on screen; Wi-Fi is not affected.";
        }
        catch (Exception ex)
        {
            Rows.Clear();
            Summary = $"Data usage is not available: {ex.Message}";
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
    private void OpenApp(DataUseRowViewModel row)
    {
        if (row.App is { } app)
            AppOpener?.Invoke(app);
    }

    [RelayCommand]
    private Task ToggleBackgroundAsync(DataUseRowViewModel row) =>
        row.App is { } app && BackgroundDataSetter is { } set
            ? set(app, !row.Row.BackgroundRestricted)
            : Task.CompletedTask;
}

public sealed class DataUseRowViewModel(DataUseRow row, AppRowViewModel? app, long largestBytes, long notableBackgroundBytes)
{
    public DataUseRow Row { get; } = row;
    public AppRowViewModel? App { get; } = app;
    public bool HasApp => App is not null;

    public string Name => App?.DisplayName ?? Row.Name;
    public string Detail => App is not null ? Row.PackageName! : Row.PackageName is null ? "System" : "";
    public string Amount => FileSizeConverter.Format(Row.TotalBytes);
    public string Split => $"Mobile {FileSizeConverter.Format(Row.MobileBytes)} · Wi-Fi {FileSizeConverter.Format(Row.WifiBytes)}";

    // Bars are relative to the biggest user, so small apps still show a visible sliver.
    public double Percent => largestBytes > 0 ? 100.0 * Row.TotalBytes / largestBytes : 0;

    public string Notes
    {
        get
        {
            var notes = new List<string>();
            if (Row.PackageName is not null && Row.BackgroundMobileBytes >= notableBackgroundBytes && Row.BackgroundMobileBytes * 2 >= Row.MobileBytes)
                notes.Add($"{FileSizeConverter.Format(Row.BackgroundMobileBytes)} of mobile data used in the background");
            if (Row.BackgroundRestricted)
                notes.Add("Background data restricted");
            return string.Join(" · ", notes);
        }
    }

    public bool HasNotes => Notes.Length > 0;
    public bool CanToggle => HasApp && Row.CanRestrict;
    public bool CanRestrict => !Row.BackgroundRestricted;
    public string ToggleText => Row.BackgroundRestricted ? "Allow background" : "Restrict background";
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
}
