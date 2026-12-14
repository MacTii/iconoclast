using System.Diagnostics;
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

        // ExecuteRemoteEnumerable is synchronous and blocks until the command finishes;
        // we move it off the UI thread with Task.Run.
        return await Task.Run(
            () => string.Join('\n', _client.ExecuteRemoteEnumerable(command, device, Encoding.UTF8)),
            ct);
    }

    public Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
        => RunAdbAsync("pull", ct, "-s", serial, "pull", remotePath, localPath);

    public Task PushAsync(string serial, string localPath, string remotePath, CancellationToken ct = default)
        => RunAdbAsync("push", ct, "-s", serial, "push", localPath, remotePath);

    private async Task RunAdbAsync(string verb, CancellationToken ct, params string[] args)
    {
        await EnsureServerAsync(ct);
        if (_adbPath is null)
            throw new AdbNotFoundException();

        var psi = new ProcessStartInfo
        {
            FileName = _adbPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi) ?? throw new AdbException($"Could not start adb for {verb}.");
        var stderr = await proc.StandardError.ReadToEndAsync(ct);
        var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        if (proc.ExitCode != 0)
        {
            var reason = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new AdbException($"adb {verb} failed: {reason.Trim()}");
        }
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
                    throw new AdbException("Failed to start the ADB server.", ex);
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
