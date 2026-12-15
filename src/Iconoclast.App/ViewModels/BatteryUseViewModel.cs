using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Battery;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

// "Battery use since last full charge" on the Dashboard.
public sealed partial class BatteryUseViewModel : ObservableObject
{
    private readonly DeviceManager _manager;

    public BatteryUseViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<BatteryUseRowViewModel> Rows { get; } = [];

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string? _warning;

    public Action<AppRowViewModel>? AppOpener { get; set; }

    public async Task LoadAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsBusy = true;
        try
        {
            var report = await _manager.GetBatteryUseAsync(serial, apps.Select(a => a.ToModel()));
            var byPackage = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);

            Rows.Clear();
            foreach (var row in report.Rows)
                Rows.Add(new BatteryUseRowViewModel(row,
                    row.PackageName is { } p ? byPackage.GetValueOrDefault(p) : null));

            var drain = report.DrainMah is { } d && report.CapacityMah is { } c and > 0
                ? $" · about {d:0} mAh used, {Percent(d / c)} of the battery"
                : "";
            Summary = $"{Hours(report.OnBattery)} on battery, {Hours(report.ScreenOffOnBattery)} of it with the screen off{drain}";
            Warning = report.HasEnoughData
                ? null
                : "Too little time on battery to tell: Android only counts while the phone is unplugged. "
                  + "Use it off the charger for a while (connect over Wi-Fi to keep Iconoclast connected), then refresh.";
        }
        catch (Exception ex)
        {
            Summary = $"Battery statistics are not available: {ex.Message}";
            Warning = null;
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
        Warning = null;
    }

    [RelayCommand]
    private void OpenApp(BatteryUseRowViewModel row)
    {
        if (row.App is { } app)
            AppOpener?.Invoke(app);
    }

    // "49%" as in the rest of the English interface; "P0" gives "49 %" even in the invariant culture.
    internal static string Percent(double fraction) => (fraction * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static string Hours(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{(int)span.TotalHours} h {span.Minutes} min" : $"{span.Minutes} min";
}

public sealed class BatteryUseRowViewModel(BatteryUseRow row, AppRowViewModel? app)
{
    public BatteryUseRow Row { get; } = row;
    public AppRowViewModel? App { get; } = app;
    public bool HasApp => App is not null;
    public bool IsHardware => Row.PackageName is null;

    public string Name => App?.DisplayName ?? Row.Name;
    public string Detail => App is not null ? Row.PackageName! : IsHardware ? "Hardware and system" : "";
    // Short sessions give fractions of a mAh, which would all round to a misleading "0 mAh".
    public string Amount => Row.MilliampHours > 0
        ? $"{Row.MilliampHours.ToString(Row.MilliampHours < 10 ? "0.0" : "0", CultureInfo.InvariantCulture)} mAh · {BatteryUseViewModel.Percent(Row.Share)}"
        : "—";
    public double Percent => Row.Share * 100;
    public string Notes => string.Join(" · ", Row.Notes);
    public bool HasNotes => Row.Notes.Count > 0;
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
}
