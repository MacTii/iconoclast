using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.App.Converters;
using Iconoclast.Application.Backup;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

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

        var (progress, ct) = Start();
        try
        {
            var result = await _manager.BackupAsync(serial, deviceName, apps.Select(a => a.ToModel()).ToList(), root,
                new BackupOptions(Photos, Contacts, Texts, AppList), progress, ct);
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
            Finish();
        }
    }

    // Returns whether the phone was changed, so the caller can refresh what shows its files.
    public async Task<bool> RestorePhotosAsync(string serial, string pickedFolder)
    {
        if (IsRunning)
            return false;

        var (progress, ct) = Start();
        try
        {
            var folder = PhotoRestore.FindBackupFolder(pickedFolder);
            var (result, record) = await _manager.RestorePhotosAsync(serial, folder, progress, ct);
            IsRunning = false;
            LastFolder = folder;
            var already = result.AlreadyThere > 0 ? $" {result.AlreadyThere} were already there." : "";
            Status = result switch
            {
                { Stopped: true } => $"Stopped after {result.Added.Count} of {result.Planned} photos. Running it again continues where it stopped.",
                { Error: { } error } => $"Copied {result.Added.Count} of {result.Planned} photos: {error}",
                { Planned: 0, AlreadyThere: 0 } => "That backup has no photos.",
                { Planned: 0 } => $"All {result.AlreadyThere} photos are already on this phone.",
                _ => $"Copied {result.Added.Count} photos to the phone.{already} Undo it from History."
            };
            return record is not null;
        }
        catch (OperationCanceledException)
        {
            IsRunning = false;
            Status = "Stopped. Nothing was copied.";
            return false;
        }
        catch (Exception ex)
        {
            IsRunning = false;
            Status = $"Could not copy the photos: {ex.Message}";
            return false;
        }
        finally
        {
            Finish();
        }
    }

    private (IProgress<BackupProgress> Progress, CancellationToken Token) Start()
    {
        IsRunning = true;
        _cts = new CancellationTokenSource();
        // Progress<T> posts each report to the UI thread, so the last one can land after the work
        // has returned and overwrite the summary; reports that arrive once it is over are dropped.
        var progress = new Progress<BackupProgress>(p =>
        {
            if (!IsRunning)
                return;
            IsIndeterminate = p.Total <= 1;
            Percent = p.Total > 0 ? 100.0 * p.Done / p.Total : 0;
            Status = p.Total > 1 ? $"{p.Step}: {p.Done} of {p.Total}…" : $"{p.Step}…";
        });
        return (progress, _cts.Token);
    }

    private void Finish()
    {
        IsRunning = false;
        IsIndeterminate = false;
        _cts?.Dispose();
        _cts = null;
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();
}
