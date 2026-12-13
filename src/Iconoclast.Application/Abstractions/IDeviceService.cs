using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;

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
}
