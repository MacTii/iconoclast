using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Devices;

namespace Iconoclast.App.ViewModels;

// Android phones reached over Wi-Fi: the "Connect by IP…" form, the Wi-Fi switch for a phone on
// the cable, and the addresses remembered so Refresh can bring a dropped phone back.
public sealed partial class WifiViewModel : ObservableObject
{
    // An address nobody answers would otherwise hold Refresh for about 20 s.
    private static readonly TimeSpan ReconnectTimeout = TimeSpan.FromSeconds(5);

    private readonly DeviceManager _manager;
    private readonly List<string> _endpoints = [];

    public WifiViewModel(DeviceManager manager) => _manager = manager;

    // Runs work in the owner's device-operation queue.
    public required Func<Func<Task>, Task> RunQueued { get; init; }

    // Reloads the device list and selects the given phone, or the first online one when null.
    public required Func<string?, Task> ShowDevice { get; init; }

    public required Action<string> ReportStatus { get; init; }

    // Saved straight away rather than on closing: a crash or a killed process must not lose the
    // phone the user just paired.
    public Action? EndpointsChanged { get; set; }

    public IReadOnlyList<string> Endpoints => _endpoints;

    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _pairingAddress = "";
    [ObservableProperty] private string _pairingCode = "";
    [ObservableProperty] private string? _formStatus;

    // Wireless endpoints are addressed as "ip:port"; a USB serial never contains a colon.
    public static bool IsWireless(Device? device) => device?.Serial.Contains(':') == true;

    public static string ToggleText(Device? device) => IsWireless(device) ? "Disconnect Wi-Fi" : "Connect over Wi-Fi";

    public void LoadEndpoints(IEnumerable<string> endpoints)
    {
        _endpoints.Clear();
        _endpoints.AddRange(endpoints.Distinct());
    }

    // Phones last used over Wi-Fi drop off when the network blips or the phone sleeps; adb does
    // not reconnect by itself.
    public async Task<(List<string> Reconnected, List<string> Unreachable)> ReconnectAsync(IReadOnlyList<Device> devices)
    {
        var missing = _endpoints
            .Where(e => !devices.Any(d => d.Serial == e && d.State == DeviceConnectionState.Online))
            .ToList();
        var results = await Task.WhenAll(missing.Select(async endpoint =>
        {
            using var timeout = new CancellationTokenSource(ReconnectTimeout);
            try
            {
                // An "offline" entry left by the drop makes adb answer "already connected" without reconnecting.
                if (devices.Any(d => d.Serial == endpoint))
                    await _manager.DisconnectWifiAsync(endpoint, timeout.Token);
                await _manager.ConnectToAddressAsync(endpoint, timeout.Token);
                return (endpoint, ok: true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return (endpoint, ok: false);
            }
        }));
        return (results.Where(r => r.ok).Select(r => r.endpoint).ToList(),
                results.Where(r => !r.ok).Select(r => r.endpoint).ToList());
    }

    [RelayCommand]
    private Task ConnectToAddressAsync() => ConnectFromFormAsync(
        "Connecting…", () => _manager.ConnectToAddressAsync(Address));

    [RelayCommand]
    private Task PairAndConnectAsync() => ConnectFromFormAsync(
        "Pairing…", () => _manager.PairAndConnectAsync(PairingAddress, PairingCode,
            string.IsNullOrWhiteSpace(Address) ? null : Address));

    private Task ConnectFromFormAsync(string progress, Func<Task<string>> connect) => RunQueued(async () =>
    {
        FormStatus = progress;
        try
        {
            var endpoint = await connect();
            Remember(endpoint);
            await ShowDevice(endpoint);
            PairingCode = "";
            FormStatus = $"Connected to {endpoint}.";
            ReportStatus($"Connected over Wi-Fi ({endpoint}).");
        }
        catch (Exception ex)
        {
            FormStatus = ex.Message;
        }
    });

    [RelayCommand]
    private Task ToggleAsync(Device? device) => RunQueued(async () =>
    {
        if (device is null or { IsIphone: true })
        {
            ReportStatus("Select a device first.");
            return;
        }

        if (IsWireless(device))
        {
            await _manager.DisconnectWifiAsync(device.Serial);
            // Disconnecting by hand means "stop", so Refresh must not bring it back.
            if (_endpoints.Remove(device.Serial))
                EndpointsChanged?.Invoke();
            await ShowDevice(null);
            ReportStatus($"Disconnected {device.Serial}.");
            return;
        }

        ReportStatus("Enabling wireless debugging…");
        var endpoint = await _manager.ConnectOverWifiAsync(device.Serial);
        Remember(endpoint);
        // The new wireless endpoint is picked so the user can unplug straight away.
        await ShowDevice(endpoint);
        ReportStatus($"Connected over Wi-Fi ({endpoint}). You can unplug the USB cable now.");
    });

    private void Remember(string endpoint)
    {
        if (_endpoints.Contains(endpoint))
            return;
        _endpoints.Add(endpoint);
        EndpointsChanged?.Invoke();
    }
}
