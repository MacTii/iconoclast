using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;

namespace Iconoclast.App.ViewModels;

public sealed partial class ConsoleViewModel : ObservableObject
{
    private readonly DeviceManager _manager;
    private string? _serial;

    public ConsoleViewModel(DeviceManager manager) => _manager = manager;

    [ObservableProperty] private string _command = string.Empty;
    [ObservableProperty] private string _output = "No device connected.";
    [ObservableProperty] private bool _isBusy;

    public void SetDevice(string? serial)
    {
        _serial = serial;
        Output = serial is null
            ? "No device connected."
            : $"Connected to {serial}. Type an adb shell command and press Run.\n";
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (_serial is not { } serial)
        {
            Output += "\n[no device]\n";
            return;
        }

        var cmd = Command.Trim();
        if (cmd.Length == 0 || IsBusy)
            return;

        IsBusy = true;
        try
        {
            var result = await _manager.RunShellAsync(serial, cmd);
            Output += $"\n$ {cmd}\n{result.TrimEnd()}\n";
        }
        catch (Exception ex)
        {
            Output += $"\n$ {cmd}\n[error] {ex.Message}\n";
        }
        finally
        {
            IsBusy = false;
            Command = string.Empty;
        }
    }
}
