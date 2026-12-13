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
    [ObservableProperty] private string _status = "No device.";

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

    private async Task LoadAsync()
    {
        if (_serial is not { } serial || IsBusy)
            return;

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
