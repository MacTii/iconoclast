using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;

namespace Iconoclast.Application.Services;

// The UI's point of contact with the device. Every modification goes through here so it
// lands in the change log and can be undone — the UI never calls IDeviceService directly.
public sealed class DeviceManager
{
    private readonly IDeviceService _device;
    private readonly IChangeLog _log;
    private readonly IPackageCatalog _catalog;

    public DeviceManager(IDeviceService device, IChangeLog log, IPackageCatalog catalog)
    {
        _device = device;
        _log = log;
        _catalog = catalog;
    }

    public Task<IReadOnlyList<Device>> GetDevicesAsync(CancellationToken ct = default)
        => _device.GetDevicesAsync(ct);

    public async Task<IReadOnlyList<InstalledApp>> GetAppsAsync(string serial, CancellationToken ct = default)
    {
        var apps = await _device.GetInstalledAppsAsync(serial, ct);
        return apps
            .Select(a => _catalog.TryGet(a.PackageName, out var info) && info is not null
                ? a with { Risk = info.Risk, RiskDescription = info.Description }
                : a)
            .ToList();
    }

    public Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default)
        => _device.GetBatteryAsync(serial, ct);

    public Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default)
        => _device.GetStorageAsync(serial, ct);

    public Task<MemoryReport> GetMemoryAsync(string serial, CancellationToken ct = default)
        => _device.GetMemoryAsync(serial, ct);

    public Task<IReadOnlyList<RemoteFile>> ListDirectoryAsync(string serial, string path, CancellationToken ct = default)
        => _device.ListDirectoryAsync(serial, path, ct);

    // Raw shell for the Console tab. Intentionally not logged — it is a power-user escape
    // hatch, not the reversible mutation path (that is ApplyAsync/UndoAsync).
    public Task<string> RunShellAsync(string serial, string command, CancellationToken ct = default)
        => _device.RunShellAsync(serial, command, ct);

    public Task<IReadOnlyList<DeviceSpec>> GetSpecificationAsync(string serial, CancellationToken ct = default)
        => _device.GetSpecificationAsync(serial, ct);

    public Task CaptureScreenshotAsync(string serial, string localPath, CancellationToken ct = default)
        => _device.CaptureScreenshotAsync(serial, localPath, ct);

    public Task StartScreenRecordingAsync(string serial, CancellationToken ct = default)
        => _device.StartScreenRecordingAsync(serial, ct);

    public Task StopScreenRecordingAsync(string serial, string localPath, CancellationToken ct = default)
        => _device.StopScreenRecordingAsync(serial, localPath, ct);

    public IAsyncEnumerable<string> StreamLogcatAsync(string serial, CancellationToken ct = default)
        => _device.StreamLogcatAsync(serial, ct);

    // Wireless debugging is a connectivity action, not a reversible device change, so it does not
    // go through the change log.
    public Task<string> ConnectOverWifiAsync(string serial, CancellationToken ct = default)
        => _device.ConnectOverWifiAsync(serial, ct);

    public Task DisconnectWifiAsync(string endpoint, CancellationToken ct = default)
        => _device.DisconnectWifiAsync(endpoint, ct);

    public Task StartScreenMirrorAsync(string serial, CancellationToken ct = default)
        => _device.StartScreenMirrorAsync(serial, ct);

    // Read-only: not written to the change log.
    public Task<AppAppearance?> GetAppAppearanceAsync(string serial, string package, string? apkPath, CancellationToken ct = default)
        => _device.GetAppAppearanceAsync(serial, package, apkPath, ct);

    public Task<AppDetails> GetAppDetailsAsync(string serial, string package, CancellationToken ct = default)
        => _device.GetAppDetailsAsync(serial, package, ct);

    // Copies files off the phone without changing it, so nothing goes to the change log.
    public Task<IReadOnlyList<string>> BackupApkAsync(string serial, string package, string localDirectory, CancellationToken ct = default)
        => _device.BackupApkAsync(serial, package, localDirectory, ct);

    public Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
        => _device.PullAsync(serial, remotePath, localPath, ct);

    public Task PushAsync(string serial, string localPath, string remoteDirectory, CancellationToken ct = default)
        => _device.PushAsync(serial, localPath, remoteDirectory, ct);

    // File deletion is irreversible, so it is not part of the reversible change log — the UI
    // confirms before calling this.
    public Task DeleteFileAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default)
        => _device.DeleteAsync(serial, remotePath, isDirectory, ct);

    public Task TrimCachesAsync(string serial, CancellationToken ct = default)
        => _device.TrimCachesAsync(serial, ct);

    public async Task<ChangeRecord> ApplyAsync(string serial, InstalledApp app, ChangeAction action, CancellationToken ct = default)
    {
        var previousState = app.State;
        bool succeeded = true;
        string? detail = null;

        try
        {
            await ExecuteAsync(serial, app.PackageName, action, ct);
        }
        catch (Exception ex)
        {
            succeeded = false;
            detail = ex.Message;
        }

        var record = new ChangeRecord
        {
            DeviceSerial = serial,
            PackageName = app.PackageName,
            Action = action,
            PreviousState = previousState,
            TimestampUtc = DateTimeOffset.UtcNow,
            Succeeded = succeeded,
            Detail = detail
        };

        var id = await _log.AppendAsync(record, ct);
        return record with { Id = id };
    }

    public async Task UndoAsync(ChangeRecord record, CancellationToken ct = default)
    {
        if (record.Reverted)
            return;

        await ExecuteAsync(record.DeviceSerial, record.PackageName, Inverse(record.Action), ct);
        await _log.MarkRevertedAsync(record.Id, ct);
    }

    public Task<IReadOnlyList<ChangeRecord>> GetHistoryAsync(string serial, CancellationToken ct = default)
        => _log.GetForDeviceAsync(serial, ct);

    private Task ExecuteAsync(string serial, string packageName, ChangeAction action, CancellationToken ct) => action switch
    {
        ChangeAction.UninstallForUser => _device.UninstallForUserAsync(serial, packageName, ct),
        ChangeAction.Reinstall => _device.ReinstallAsync(serial, packageName, ct),
        ChangeAction.Disable => _device.DisableAsync(serial, packageName, ct),
        ChangeAction.Enable => _device.EnableAsync(serial, packageName, ct),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action.")
    };

    private static ChangeAction Inverse(ChangeAction action) => action switch
    {
        ChangeAction.UninstallForUser => ChangeAction.Reinstall,
        ChangeAction.Reinstall => ChangeAction.UninstallForUser,
        ChangeAction.Disable => ChangeAction.Enable,
        ChangeAction.Enable => ChangeAction.Disable,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "This action cannot be undone.")
    };
}
