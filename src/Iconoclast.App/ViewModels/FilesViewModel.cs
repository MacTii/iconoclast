using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Files;

namespace Iconoclast.App.ViewModels;

public sealed partial class FilesViewModel : ObservableObject
{
    private const string Root = "/sdcard";
    private readonly DeviceManager _manager;
    private string? _serial;

    public FilesViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<RemoteFile> Entries { get; } = [];

    [ObservableProperty] private string _currentPath = Root;
    [ObservableProperty] private RemoteFile? _selectedEntry;
    [ObservableProperty] private bool _isBusy;
    // What IsBusy is waiting for, shown over the view while it lasts.
    [ObservableProperty] private string _busyText = "";
    [ObservableProperty] private string _status = "No device.";

    // A second Delete click on the same entry confirms it — avoids a modal dialog while
    // still guarding an irreversible action.
    private RemoteFile? _pendingDelete;

    partial void OnSelectedEntryChanged(RemoteFile? value) => _pendingDelete = null;

    public void SetDevice(string? serial)
    {
        _serial = serial;
        Entries.Clear();
        if (serial is null)
        {
            Status = "No device.";
            return;
        }
        CurrentPath = Root;
        _ = LoadAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task UpAsync()
    {
        var path = CurrentPath.TrimEnd('/');
        var slash = path.LastIndexOf('/');
        CurrentPath = slash <= 0 ? "/" : path[..slash];
        return LoadAsync();
    }

    [RelayCommand]
    private Task OpenAsync()
    {
        if (SelectedEntry is { IsDirectory: true } dir)
        {
            CurrentPath = dir.Path;
            return LoadAsync();
        }
        return Task.CompletedTask;
    }

    // Called from the view, which owns the file picker.
    public async Task PushFromAsync(string localPath)
    {
        if (_serial is not { } serial || IsBusy)
            return;

        BusyText = "Uploading to the phone…";
        IsBusy = true;
        try
        {
            await _manager.PushAsync(serial, localPath, CurrentPath);
            Status = $"Uploaded {System.IO.Path.GetFileName(localPath)} to {CurrentPath}";
        }
        catch (Exception ex)
        {
            Status = $"Upload failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
        await LoadAsync();
    }

    // Called from the view, which owns the folder picker.
    public async Task PullToAsync(RemoteFile file, string localDirectory)
    {
        if (_serial is not { } serial || IsBusy)
            return;

        BusyText = "Copying to this PC…";
        IsBusy = true;
        try
        {
            var localPath = System.IO.Path.Combine(localDirectory, file.Name);
            await _manager.PullAsync(serial, file.Path, localPath);
            Status = $"Saved to {localPath}";
        }
        catch (Exception ex)
        {
            Status = $"Pull failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync()
    {
        if (_serial is not { } serial || SelectedEntry is not { } entry || IsBusy)
            return;

        if (!ReferenceEquals(_pendingDelete, entry))
        {
            _pendingDelete = entry;
            Status = $"Click Delete again to permanently remove \"{entry.Name}\".";
            return;
        }

        _pendingDelete = null;
        BusyText = "Deleting…";
        IsBusy = true;
        try
        {
            await _manager.DeleteFileAsync(serial, entry.Path, entry.IsDirectory);
            Status = $"Deleted \"{entry.Name}\".";
        }
        catch (Exception ex)
        {
            Status = $"Delete failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_serial is not { } serial || IsBusy)
            return;

        BusyText = "Reading the folder…";
        IsBusy = true;
        try
        {
            var items = await _manager.ListDirectoryAsync(serial, CurrentPath);
            Entries.Clear();
            foreach (var item in items)
                Entries.Add(item);
            Status = $"{items.Count} items · {CurrentPath}";
        }
        catch (Exception ex)
        {
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
