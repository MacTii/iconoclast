using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Abstractions;

// Jedna abstrakcja na platformę urządzenia. Android dostaje pełną implementację,
// iOS dołączymy później jako osobną implementację tego samego interfejsu.
// Operacje niskopoziomowe rzucają wyjątkiem przy niepowodzeniu; decyzję o logowaniu
// i cofaniu podejmuje DeviceManager.
public interface IDeviceService
{
    Task<IReadOnlyList<Device>> GetDevicesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(string serial, CancellationToken ct = default);

    Task UninstallForUserAsync(string serial, string packageName, CancellationToken ct = default);
    Task ReinstallAsync(string serial, string packageName, CancellationToken ct = default);
    Task DisableAsync(string serial, string packageName, CancellationToken ct = default);
    Task EnableAsync(string serial, string packageName, CancellationToken ct = default);

    // Bezpieczne, globalne przycięcie cache (pm trim-caches) — nie kasuje danych aplikacji.
    Task TrimCachesAsync(string serial, CancellationToken ct = default);

    Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default);
    Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default);
}
