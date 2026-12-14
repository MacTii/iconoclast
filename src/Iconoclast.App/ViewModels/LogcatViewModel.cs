using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

public sealed partial class LogcatViewModel : ObservableObject
{
    private const int MaxLines = 1500;

    private readonly DeviceManager _manager;
    private string? _serial;
    private CancellationTokenSource? _cts;

    public LogcatViewModel(DeviceManager manager) => _manager = manager;

    public ObservableCollection<string> Lines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleButtonText))]
    private bool _isStreaming;

    [ObservableProperty] private string _status = "No device.";

    // Case-insensitive substring filter applied to incoming lines.
    [ObservableProperty] private string _filter = string.Empty;

    public string ToggleButtonText => IsStreaming ? "Stop" : "Start";

    public void SetDevice(string? serial)
    {
        Stop();
        _serial = serial;
        Lines.Clear();
        Status = serial is null ? "No device." : "Ready. Press Start to stream logcat.";
    }

    [RelayCommand]
    private void ToggleStream()
    {
        if (IsStreaming)
            Stop();
        else
            Start();
    }

    [RelayCommand]
    private void Clear() => Lines.Clear();

    private void Start()
    {
        if (_serial is not { } serial || IsStreaming)
            return;

        _cts = new CancellationTokenSource();
        IsStreaming = true;
        Status = "Streaming…";
        _ = PumpAsync(serial, _cts.Token);
    }

    private void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        IsStreaming = false;
    }

    private async Task PumpAsync(string serial, CancellationToken ct)
    {
        try
        {
            await foreach (var line in _manager.StreamLogcatAsync(serial, ct))
            {
                var filter = Filter;
                if (!string.IsNullOrEmpty(filter) && line.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                Dispatcher.UIThread.Post(() => Append(line));
            }
        }
        catch (OperationCanceledException)
        {
            // normal stop
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() => Status = $"Logcat error: {ex.Message}");
        }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                IsStreaming = false;
                if (Status == "Streaming…")
                    Status = "Stopped.";
            });
        }
    }

    private void Append(string line)
    {
        Lines.Add(line);
        while (Lines.Count > MaxLines)
            Lines.RemoveAt(0);
    }
}
