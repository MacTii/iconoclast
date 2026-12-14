using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;

namespace Iconoclast.Application.Abstractions;

// One abstraction per device platform. Android gets a full implementation;
// iOS will be added later as a separate implementation of the same interface.
// Low-level operations throw on failure; the decision about logging
// and undo is made by DeviceManager.
public interface IDeviceService
{
    Task<IReadOnlyList<Device>> GetDevicesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(string serial, CancellationToken ct = default);

    Task UninstallForUserAsync(string serial, string packageName, CancellationToken ct = default);
    Task ReinstallAsync(string serial, string packageName, CancellationToken ct = default);
    Task DisableAsync(string serial, string packageName, CancellationToken ct = default);
    Task EnableAsync(string serial, string packageName, CancellationToken ct = default);

    // Safe, global cache trim (pm trim-caches) — does not delete app data.
    Task TrimCachesAsync(string serial, CancellationToken ct = default);

    Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default);
    Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default);
    Task<MemoryReport> GetMemoryAsync(string serial, CancellationToken ct = default);

    // Read-only helpers for the Files and Console tabs. These do not go through the change
    // log, so they must not be used for reversible mutations — those stay on the methods above.
    Task<IReadOnlyList<RemoteFile>> ListDirectoryAsync(string serial, string path, CancellationToken ct = default);
    Task<string> RunShellAsync(string serial, string command, CancellationToken ct = default);

    // Copy a file from the device to localPath on this PC.
    Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default);

    // Upload a local file into the given directory on the device.
    Task PushAsync(string serial, string localPath, string remoteDirectory, CancellationToken ct = default);

    // Delete a file or directory on the device. Irreversible — callers confirm first.
    Task DeleteAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default);

    Task<IReadOnlyList<DeviceSpec>> GetSpecificationAsync(string serial, CancellationToken ct = default);

    // Capture a screenshot to localPath on this PC.
    Task CaptureScreenshotAsync(string serial, string localPath, CancellationToken ct = default);

    // Start/stop a screen recording; stop saves the resulting video to localPath on this PC.
    Task StartScreenRecordingAsync(string serial, CancellationToken ct = default);
    Task StopScreenRecordingAsync(string serial, string localPath, CancellationToken ct = default);

    // Live logcat stream; cancel the token to stop.
    IAsyncEnumerable<string> StreamLogcatAsync(string serial, CancellationToken ct = default);
}
