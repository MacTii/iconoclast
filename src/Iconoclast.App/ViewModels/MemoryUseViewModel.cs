using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.Application.Diagnostics;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.App.ViewModels;

// "Memory in use" on the Dashboard. Read on request only: measuring every process keeps a slow
// phone busy for over ten seconds.
public sealed partial class MemoryUseViewModel : ObservableObject
{
    private readonly DeviceManager _manager;

    public MemoryUseViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<MemoryRowViewModel> Rows { get; } = [];

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _hasChecked;
    [ObservableProperty] private string _summary = DefaultSummary;

    private const string DefaultSummary =
        "Which apps hold RAM right now, and which of them run in the background on their own. Checking takes a few seconds.";

    public string CheckText => HasChecked ? "Check again" : "Check now";

    partial void OnHasCheckedChanged(bool value) => OnPropertyChanged(nameof(CheckText));

    public Action<AppRowViewModel>? AppOpener { get; set; }

    // Set by the owner: stopping goes through the device queue.
    public Func<AppRowViewModel, Task>? Stopper { get; set; }

    public async Task LoadAsync(string serial, IReadOnlyList<AppRowViewModel> apps)
    {
        IsBusy = true;
        try
        {
            var report = await _manager.GetMemoryUseAsync(serial, apps.Select(a => a.ToModel()));
            var byPackage = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);
            var largest = report.Rows.Count > 0 ? report.Rows.Max(r => r.Bytes) : 0;

            Rows.Clear();
            foreach (var row in report.Rows)
                Rows.Add(new MemoryRowViewModel(row, row.PackageName is { } p ? byPackage.GetValueOrDefault(p) : null, largest));

            var cached = report.CachedBytes;
            Summary = $"{FileSizeConverter.Format(report.UsedBytes)} of {FileSizeConverter.Format(report.TotalBytes)} in use, "
                      + $"{FileSizeConverter.Format(report.FreeBytes - cached)} free and {FileSizeConverter.Format(cached)} held by "
                      + "cached apps, which Android drops by itself as soon as memory is needed. Stopping only helps with "
                      + "apps that run in the background on their own; they may start again later.";
            HasChecked = true;
        }
        catch (Exception ex)
        {
            Rows.Clear();
            Summary = $"Memory use is not available: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Clear()
    {
        Rows.Clear();
        HasChecked = false;
        Summary = DefaultSummary;
    }

    [RelayCommand]
    private void OpenApp(MemoryRowViewModel row)
    {
        if (row.App is { } app)
            AppOpener?.Invoke(app);
    }

    [RelayCommand]
    private Task StopAsync(MemoryRowViewModel row) =>
        row.App is { } app && Stopper is { } stop ? stop(app) : Task.CompletedTask;
}

public sealed class MemoryRowViewModel(MemoryRow row, AppRowViewModel? app, long largestBytes)
{
    public AppRowViewModel? App { get; } = app;
    public bool HasApp => App is not null;
    public bool CanStop => HasApp && row.CanStop;

    public string Name => App?.DisplayName ?? row.Name;
    public string Detail => App?.PackageName ?? "";
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();
    public string Amount => FileSizeConverter.Format(row.Bytes);
    public double Percent => largestBytes > 0 ? 100.0 * row.Bytes / largestBytes : 0;

    public string StateText => row.State switch
    {
        ProcessState.Native or ProcessState.System or ProcessState.Persistent => "Part of Android, always running",
        ProcessState.Foreground => "On screen",
        ProcessState.Visible => "Visible, or working for what is on screen",
        ProcessState.Perceptible => "Running in the background (music, navigation, sync…)",
        ProcessState.Service => "Running a background service",
        ProcessState.Home => "Home screen",
        ProcessState.Previous => "The app used last, kept for switching back",
        ProcessState.Cached => "Cached: freed automatically when memory is needed",
        _ => ""
    };

    public bool IsBackground => row.State is ProcessState.Service or ProcessState.Perceptible;
}
