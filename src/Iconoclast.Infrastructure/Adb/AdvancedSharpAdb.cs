using System.Text;
using AdvancedSharpAdbClient;
using AdvancedSharpAdbClient.Models;

namespace Iconoclast.Infrastructure.Adb;

internal sealed class AdvancedSharpAdb : IAdb
{
    private readonly AdbClient _client = new();
    private readonly string? _adbPath;
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private bool _serverReady;

    public AdvancedSharpAdb()
    {
        _adbPath = AdbLocator.Locate();
    }

    public async Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        var devices = await _client.GetDevicesAsync(ct);
        return devices
            .Select(d => new AdbDevice(d.Serial, d.State.ToString(), d.Model, d.Product, d.Name))
            .ToList();
    }

    public async Task<string> ShellAsync(string serial, string command, CancellationToken ct = default)
    {
        await EnsureServerAsync(ct);
        var device = new DeviceData { Serial = serial };

        // ExecuteRemoteEnumerable jest synchroniczne i blokuje do końca polecenia;
        // odsuwamy je z wątku UI przez Task.Run.
        return await Task.Run(
            () => string.Join('\n', _client.ExecuteRemoteEnumerable(command, device, Encoding.UTF8)),
            ct);
    }

    private async Task EnsureServerAsync(CancellationToken ct)
    {
        if (_serverReady)
            return;

        await _startGate.WaitAsync(ct);
        try
        {
            if (_serverReady)
                return;

            if (_adbPath is null)
                throw new AdbNotFoundException();

            await Task.Run(() =>
            {
                try
                {
                    if (!AdbServer.Instance.GetStatus().IsRunning)
                        new AdbServer().StartServer(_adbPath, false);
                }
                catch (Exception ex) when (ex is not AdbNotFoundException)
                {
                    throw new AdbException("Nie udało się uruchomić serwera ADB.", ex);
                }
            }, ct);

            _serverReady = true;
        }
        finally
        {
            _startGate.Release();
        }
    }
}
