using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

public sealed partial class PhotosViewModel : ObservableObject
{
    private const int MaxThumbnails = 40;
    private readonly DeviceManager _manager;
    private string? _serial;

    public PhotosViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<PhotoItemViewModel> Photos { get; } = [];

    [ObservableProperty] private PhotoItemViewModel? _selectedPhoto;
    [ObservableProperty] private string _folder = "/sdcard/DCIM/Camera";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "No device.";

    public void SetDevice(string? serial)
    {
        _serial = serial;
        Photos.Clear();
        if (serial is null)
        {
            Status = "No device.";
            return;
        }
        _ = LoadAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    // Load whatever path is in the Folder box (the "Go" button / Enter).
    [RelayCommand]
    private Task GoAsync() => LoadAsync();

    // Jump to a well-known gallery folder from a quick-pick button.
    [RelayCommand]
    private Task OpenFolderAsync(string path)
    {
        Folder = path;
        return LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_serial is not { } serial || IsBusy)
            return;

        IsBusy = true;
        try
        {
            var all = await _manager.ListDirectoryAsync(serial, Folder);
            var media = all.Where(f => !f.IsDirectory && IsMedia(f.Name)).Take(60).ToList();

            Photos.Clear();
            foreach (var file in media)
                Photos.Add(new PhotoItemViewModel(file));

            Status = media.Count == 0 ? $"No photos in {Folder}" : $"{media.Count} items · {Folder}";
            _ = LoadThumbnailsAsync(serial, Photos.ToList());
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

    // Pulls each image into a temp cache and decodes a downscaled thumbnail. Failures (e.g.
    // demo mode, or formats Skia can't decode) just leave the colored placeholder in place.
    private async Task LoadThumbnailsAsync(string serial, IReadOnlyList<PhotoItemViewModel> items)
    {
        var cache = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "iconoclast-thumbs");
        System.IO.Directory.CreateDirectory(cache);

        foreach (var item in items.Where(i => !i.IsVideo).Take(MaxThumbnails))
        {
            try
            {
                var local = System.IO.Path.Combine(cache, Sanitize(serial) + "_" + Sanitize(item.Name));
                await _manager.PullAsync(serial, item.File.Path, local);

                if (System.IO.File.Exists(local) && new System.IO.FileInfo(local).Length > 0)
                {
                    await using var stream = System.IO.File.OpenRead(local);
                    item.Thumbnail = Bitmap.DecodeToWidth(stream, 240);
                }
            }
            catch
            {
                // keep placeholder
            }
        }
    }

    private static bool IsMedia(string name)
    {
        string[] ext = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".bmp", ".mp4", ".mov", ".mkv"];
        return ext.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    private static string Sanitize(string value)
        => string.Concat(value.Split(System.IO.Path.GetInvalidFileNameChars()));
}
