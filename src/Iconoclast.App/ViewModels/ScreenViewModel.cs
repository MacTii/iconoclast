using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

public sealed partial class ScreenViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private readonly IScrcpySetup _scrcpy;
    private string? _serial;

    public ScreenViewModel(DeviceManager manager, IScrcpySetup scrcpy)
    {
        _manager = manager;
        _scrcpy = scrcpy;
        _isScrcpyMissing = !scrcpy.IsAvailable;
        _isScrcpyOutdated = scrcpy.NeedsUpdate;
    }

    [ObservableProperty] private bool _isScrcpyMissing;
    [ObservableProperty] private bool _isScrcpyOutdated;
    [ObservableProperty] private bool _isDownloadingScrcpy;
    [ObservableProperty] private string _scrcpyDownloadText = "";

    public bool CanDownloadScrcpy => _scrcpy.CanDownload;
    public string ScrcpyUpdateText => $"Update scrcpy to {_scrcpy.Version}";

    [ObservableProperty] private Bitmap? _preview;
    [ObservableProperty] private bool _isBusy;
    // What IsBusy is waiting for, shown over the view while it lasts.
    [ObservableProperty] private string _busyText = "";
    [ObservableProperty] private string _status = "No device.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordButtonText))]
    private bool _isRecording;

    public string RecordButtonText => IsRecording ? "Stop & save recording" : "Record screen";

    // Set by the view when the user picks a destination for the last screenshot.
    public string? LastScreenshotPath { get; private set; }

    public void SetDevice(string? serial)
    {
        _serial = serial;
        Preview = null;
        IsRecording = false;
        LastScreenshotPath = null;
        Status = serial is null ? "No device." : "Ready. Capture a screenshot or record the screen.";
    }

    [RelayCommand]
    private async Task CaptureAsync()
    {
        if (_serial is not { } serial || IsBusy)
            return;

        BusyText = "Taking a screenshot…";
        IsBusy = true;
        try
        {
            var local = CachePath(serial, $"screen_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            await _manager.CaptureScreenshotAsync(serial, local);

            if (System.IO.File.Exists(local) && new System.IO.FileInfo(local).Length > 0)
            {
                await using var stream = System.IO.File.OpenRead(local);
                Preview = new Bitmap(stream);
                LastScreenshotPath = local;
                Status = $"Screenshot captured → {local}";
            }
            else
            {
                Status = "Demo mode — connect a device for a real screenshot.";
            }
        }
        catch (Exception ex)
        {
            Status = $"Capture failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DownloadScrcpyAsync()
    {
        IsDownloadingScrcpy = true;
        try
        {
            await _scrcpy.InstallAsync(new Progress<double>(f => ScrcpyDownloadText = $"Downloading scrcpy… {f:P0}"));
            IsScrcpyMissing = !_scrcpy.IsAvailable;
            IsScrcpyOutdated = _scrcpy.NeedsUpdate;
            Status = $"scrcpy {_scrcpy.Version} is ready.";
            if (!IsScrcpyMissing)
                await MirrorAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = ex.Message;
        }
        finally
        {
            IsDownloadingScrcpy = false;
            ScrcpyDownloadText = "";
        }
    }

    [RelayCommand]
    private async Task MirrorAsync()
    {
        // It may have been put in place by hand since the tab was opened.
        IsScrcpyMissing = !_scrcpy.IsAvailable;
        if (_serial is not { } serial || IsScrcpyMissing)
            return;

        try
        {
            await _manager.StartScreenMirrorAsync(serial);
            Status = "Live mirror opened in a separate window (scrcpy).";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    [RelayCommand]
    private async Task ToggleRecordingAsync()
    {
        if (_serial is not { } serial || IsBusy)
            return;

        BusyText = IsRecording ? "Saving the recording…" : "Starting the recording…";
        IsBusy = true;
        try
        {
            if (!IsRecording)
            {
                await _manager.StartScreenRecordingAsync(serial);
                IsRecording = true;
                Status = "Recording… click again to stop and save (max ~3 min).";
            }
            else
            {
                var local = CachePath(serial, $"recording_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
                await _manager.StopScreenRecordingAsync(serial, local);
                IsRecording = false;
                Status = System.IO.File.Exists(local) && new System.IO.FileInfo(local).Length > 0
                    ? $"Recording saved → {local}"
                    : "Demo mode — recording not available.";
            }
        }
        catch (Exception ex)
        {
            IsRecording = false;
            Status = $"Recording failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Copy the last screenshot to a user-chosen folder (the view owns the picker).
    public async Task SaveScreenshotToAsync(string localDirectory)
    {
        if (LastScreenshotPath is not { } source || !System.IO.File.Exists(source))
        {
            Status = "Capture a screenshot first.";
            return;
        }

        try
        {
            var target = System.IO.Path.Combine(localDirectory, System.IO.Path.GetFileName(source));
            await Task.Run(() => System.IO.File.Copy(source, target, overwrite: true));
            Status = $"Saved to {target}";
        }
        catch (Exception ex)
        {
            Status = $"Save failed: {ex.Message}";
        }
    }

    private static string CachePath(string serial, string name)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "iconoclast-screen");
        System.IO.Directory.CreateDirectory(dir);
        return System.IO.Path.Combine(dir, name);
    }
}
