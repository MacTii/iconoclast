using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Files;

namespace Iconoclast.App.ViewModels;

public sealed partial class PhotosViewModel : ObservableObject
{
    // Thumbnails are cut from the full file, which a phone sends at a few MB each, so the grid
    // grows a page at a time instead of fetching a whole camera roll.
    private const int PageSize = 60;
    private const int PreviewWidth = 1600;
    private static readonly string Cache = Path.Combine(Path.GetTempPath(), "iconoclast-thumbs");
    // Paging through a camera roll would otherwise pile up hundreds of MB in one sitting.
    private const long CacheLimitBytes = 500L * 1024 * 1024;

    private readonly DeviceManager _manager;
    private string? _serial;
    private List<RemoteFileStat> _all = [];
    private CancellationTokenSource _thumbnails = new();
    private IReadOnlyList<PhotoItemViewModel>? _pendingDelete;

    public PhotosViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<PhotoItemViewModel> Photos { get; } = [];

    // Called after a deletion, so History shows the new entry.
    public Func<Task>? AfterChange { get; set; }

    [ObservableProperty] private PhotoItemViewModel? _selectedPhoto;
    private const string CameraFolder = "/sdcard/DCIM/Camera";
    private const string CameraRoot = "/sdcard/DCIM";

    [ObservableProperty] private string _folder = CameraFolder;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = "Loading photos…";
    [ObservableProperty] private string _status = "No device.";
    [ObservableProperty] private bool _hasMore;

    [ObservableProperty] private bool _isPreviewOpen;
    [ObservableProperty] private PhotoItemViewModel? _previewItem;
    [ObservableProperty] private Bitmap? _previewImage;
    [ObservableProperty] private bool _isPreviewLoading;

    public IReadOnlyList<PhotoItemViewModel> SelectedPhotos { get; private set; } = [];
    public bool HasSelection => SelectedPhotos.Count > 0;
    public string DeleteText => _pendingDelete is null ? "Delete from phone" : $"Click again to delete {SelectedPhotos.Count}";

    public void SetSelection(IEnumerable<PhotoItemViewModel> selected)
    {
        SelectedPhotos = selected.ToList();
        _pendingDelete = null;
        OnPropertyChanged(nameof(SelectedPhotos));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(DeleteText));
    }

    public void SetDevice(string? serial)
    {
        _serial = serial;
        ClosePreview();
        Photos.Clear();
        _all = [];
        HasMore = false;
        if (serial is null)
        {
            Status = "No device.";
            return;
        }
        _ = LoadAsync();
    }

    public Task ReloadAsync() => _serial is null ? Task.CompletedTask : LoadAsync();

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    // Load whatever path is in the Folder box (the "Go" button / Enter).
    [RelayCommand]
    private Task GoAsync() => LoadAsync();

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

        BusyText = "Loading photos…";
        IsBusy = true;
        try
        {
            _all = Media(await _manager.ListFolderFilesAsync(serial, Folder));
            // DCIM and Pictures usually hold only folders, and some phones name the camera's own
            // (Sony: DCIM/100ANDRO), so an empty folder shows the photos found below it instead.
            if (_all.Count == 0 && Folder.TrimEnd('/') == CameraFolder)
                Folder = CameraRoot;
            if (_all.Count == 0 && Folder.StartsWith("/sdcard/", StringComparison.Ordinal))
                _all = Media(await _manager.ListFilesAsync(serial, Folder));
            _thumbnails.Cancel();
            _thumbnails = new CancellationTokenSource();
            Photos.Clear();
            ShowNextPage();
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

    private static List<RemoteFileStat> Media(IEnumerable<RemoteFileStat> files) =>
        files.Where(f => IsMedia(f.Path)).OrderByDescending(f => f.Modified).ToList();

    [RelayCommand]
    private void ShowMore() => ShowNextPage();

    private void ShowNextPage()
    {
        var page = _all.Skip(Photos.Count).Take(PageSize).Select(f => new PhotoItemViewModel(f)).ToList();
        foreach (var item in page)
            Photos.Add(item);
        HasMore = Photos.Count < _all.Count;
        Status = _all.Count == 0
            ? $"No photos or videos in {Folder}"
            : $"{_all.Count} {(_all.Count == 1 ? "item" : "items")} in {Folder}, newest first. Double-click one to view it; Ctrl or Shift picks several.";
        if (_serial is { } serial)
            _ = LoadThumbnailsAsync(serial, page, _thumbnails.Token);
    }

    // Failures (demo mode, formats Skia cannot decode) just leave the colored placeholder.
    private async Task LoadThumbnailsAsync(string serial, IReadOnlyList<PhotoItemViewModel> items, CancellationToken ct)
    {
        foreach (var item in items.Where(i => !i.IsVideo))
        {
            if (ct.IsCancellationRequested)
                return;
            try
            {
                if (await FetchAsync(serial, item) is { } local)
                {
                    await using var stream = File.OpenRead(local);
                    item.Thumbnail = Bitmap.DecodeToWidth(stream, 240);
                }
            }
            catch (Exception)
            {
                // keep placeholder
            }
        }
    }

    // The local copy is keyed by phone, path, size and date, so an edited or replaced file is
    // fetched again while an unchanged one is reused by both the thumbnail and the preview.
    private async Task<string?> FetchAsync(string serial, PhotoItemViewModel item)
    {
        Directory.CreateDirectory(Cache);
        var key = $"{serial}|{item.Stat.Path}|{item.Stat.Bytes}|{item.Stat.Modified.ToUnixTimeSeconds()}";
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)), 0, 10);
        var local = Path.Combine(Cache, hash + Path.GetExtension(item.Name).ToLowerInvariant());
        if (!File.Exists(local) || new FileInfo(local).Length != item.Stat.Bytes)
        {
            await _manager.PullAsync(serial, item.Stat.Path, local);
            TrimCache(keep: local);
        }
        return File.Exists(local) && new FileInfo(local).Length > 0 ? local : null;
    }

    // The copies are the user's own photos, so they live for one session only: cleared when the
    // app closes, and again at start in case the last session ended in a crash.
    public static void ClearCache()
    {
        if (!Directory.Exists(Cache))
            return;
        foreach (var file in Directory.EnumerateFiles(Cache))
            TryDelete(file);
        try { Directory.Delete(Cache); }
        catch (IOException) { /* a photo still open in the PC's viewer */ }
    }

    private static void TrimCache(string keep)
    {
        var files = new DirectoryInfo(Cache).GetFiles().OrderBy(f => f.LastWriteTimeUtc).ToList();
        var total = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            if (total <= CacheLimitBytes)
                break;
            if (string.Equals(file.FullName, keep, StringComparison.OrdinalIgnoreCase))
                continue;
            total -= file.Length;
            TryDelete(file.FullName);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [RelayCommand]
    private Task OpenPreviewAsync() => SelectedPhoto is { } item ? ShowPreviewAsync(item) : Task.CompletedTask;

    [RelayCommand]
    private Task NextAsync() => StepAsync(+1);

    [RelayCommand]
    private Task PreviousAsync() => StepAsync(-1);

    private async Task StepAsync(int step)
    {
        if (PreviewItem is null)
            return;
        var index = Photos.IndexOf(PreviewItem) + step;
        if (index >= Photos.Count && HasMore)
            ShowNextPage();
        if (index >= 0 && index < Photos.Count)
        {
            SelectedPhoto = Photos[index];
            await ShowPreviewAsync(Photos[index]);
        }
    }

    [RelayCommand]
    private void ClosePreview()
    {
        IsPreviewOpen = false;
        PreviewItem = null;
        PreviewImage = null;
    }

    private async Task ShowPreviewAsync(PhotoItemViewModel item)
    {
        if (_serial is not { } serial)
            return;
        PreviewItem = item;
        PreviewImage = null;
        IsPreviewOpen = true;
        if (item.IsVideo)
            return;

        IsPreviewLoading = true;
        try
        {
            if (await FetchAsync(serial, item) is { } local && PreviewItem == item)
            {
                await using var stream = File.OpenRead(local);
                PreviewImage = Bitmap.DecodeToWidth(stream, PreviewWidth);
            }
        }
        catch (Exception)
        {
            // An image Skia cannot decode (HEIC on some systems) can still be opened on the PC.
        }
        finally
        {
            IsPreviewLoading = false;
        }
    }

    // Hands the file to the PC's own photo viewer or video player.
    [RelayCommand]
    private async Task OpenOnPcAsync()
    {
        if (_serial is not { } serial || (PreviewItem ?? SelectedPhoto) is not { } item)
            return;
        try
        {
            BusyText = item.IsVideo ? "Copying the video to this PC…" : "Copying the photo to this PC…";
            IsBusy = true;
            if (await FetchAsync(serial, item) is { } local)
                Process.Start(new ProcessStartInfo(local) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Status = $"Could not open {item.Name}: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SaveSelectedToAsync(string localDirectory)
    {
        var items = IsPreviewOpen && PreviewItem is { } shown ? [shown] : SelectedPhotos;
        if (_serial is not { } serial || items.Count == 0)
            return;
        BusyText = $"Copying {items.Count} file(s) to this PC…";
        IsBusy = true;
        try
        {
            await _manager.PullFilesAsync(serial, items.Select(i => i.Stat.Path).ToList(), localDirectory);
            Status = $"Saved {items.Count} file(s) to {localDirectory}.";
        }
        catch (Exception ex)
        {
            Status = $"Copy failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // A second click confirms, as in the Files tab. The files are copied to this PC first, so the
    // deletion can be undone from History.
    [RelayCommand]
    private async Task DeleteSelectedAsync()
    {
        var items = IsPreviewOpen && PreviewItem is { } shown ? [shown] : SelectedPhotos;
        if (_serial is not { } serial || items.Count == 0)
            return;
        if (_pendingDelete is null || !_pendingDelete.SequenceEqual(items))
        {
            _pendingDelete = items;
            OnPropertyChanged(nameof(DeleteText));
            Status = $"Click again to delete {items.Count} file(s) from the phone. A copy stays on this PC and History can put them back.";
            return;
        }

        _pendingDelete = null;
        OnPropertyChanged(nameof(DeleteText));
        BusyText = $"Keeping a copy and deleting {items.Count} file(s)…";
        IsBusy = true;
        try
        {
            var record = await _manager.DeleteFilesAsync(serial, items.Select(i => i.Stat).ToList());
            Status = record.Succeeded
                ? (record.Detail ?? $"Deleted {record.PackageName} from the phone.") + " Undo it from History."
                : $"Nothing was deleted: {record.Detail}";
        }
        finally
        {
            IsBusy = false;
        }

        ClosePreview();
        await LoadAsync();
        if (AfterChange is { } after)
            await after();
    }

    private static bool IsMedia(string name)
    {
        string[] ext = [".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".bmp", ".mp4", ".mov", ".mkv"];
        return ext.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }
}
