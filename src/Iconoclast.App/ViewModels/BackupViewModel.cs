using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.Application.Backup;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

// "Back up to PC" on the Dashboard: what to copy, progress, and the outcome.
public sealed partial class BackupViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private CancellationTokenSource? _cts;

    public BackupViewModel(DeviceManager manager) => _manager = manager;

    [ObservableProperty] private bool _photos = true;
    [ObservableProperty] private bool _contacts = true;
    [ObservableProperty] private bool _texts = true;
    [ObservableProperty] private bool _appList = true;

    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private string? _status;
    [ObservableProperty] private string? _lastFolder;

    public bool HasStatus => Status is not null;
    partial void OnStatusChanged(string? value) => OnPropertyChanged(nameof(HasStatus));

    public async Task RunAsync(string serial, string deviceName, IReadOnlyList<AppRowViewModel> apps, string root)
    {
        if (IsRunning)
            return;

        IsRunning = true;
        _cts = new CancellationTokenSource();
        // Progress<T> posts each report to the UI thread, so the last one can land after the backup
        // has returned and overwrite the summary; reports that arrive once it is over are dropped.
        var progress = new Progress<BackupProgress>(p =>
        {
            if (!IsRunning)
                return;
            IsIndeterminate = p.Total <= 1;
            Percent = p.Total > 0 ? 100.0 * p.Done / p.Total : 0;
            Status = p.Total > 1 ? $"{p.Step}: {p.Done} of {p.Total}…" : $"{p.Step}…";
        });

        try
        {
            var result = await _manager.BackupAsync(serial, deviceName, apps.Select(a => a.ToModel()).ToList(), root,
                new BackupOptions(Photos, Contacts, Texts, AppList), progress, _cts.Token);
            IsRunning = false;
            LastFolder = result.Folder;
            var photos = Photos
                ? $" Photos: {result.FilesCopied} new ({FileSizeConverter.Format(result.BytesCopied)}), {result.FilesAlreadyThere} already there."
                : "";
            Status = $"Backed up to {result.Folder}.{photos}" + (result.Notes.Count > 0 ? " " + string.Join(" ", result.Notes) : "");
        }
        catch (OperationCanceledException)
        {
            IsRunning = false;
            Status = "Backup stopped. Files copied so far are kept; running it again continues where it stopped.";
        }
        catch (Exception ex)
        {
            IsRunning = false;
            Status = $"Backup failed: {ex.Message}";
        }
        finally
        {
            IsRunning = false;
            IsIndeterminate = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();
}
