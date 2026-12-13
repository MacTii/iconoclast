using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Infrastructure.Demo;

// Fake device with sample data. Lets you view and click the UI without a phone
// connected (--demo mode). Changes are in-memory only.
internal sealed class DemoDeviceService : IDeviceService
{
    private const string Serial = "demo-pixel-7";
    private readonly Dictionary<string, AppState> _states = new(StringComparer.Ordinal);

    public DemoDeviceService()
    {
        foreach (var (pkg, _, _, state) in Seed)
            _states[pkg] = state;
    }

    public Task<IReadOnlyList<Device>> GetDevicesAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Device>>(
        [
            new Device
            {
                Serial = Serial,
                Manufacturer = "Google",
                Model = "Pixel 7",
                AndroidVersion = "14",
                SdkLevel = 34,
                State = DeviceConnectionState.Online
            }
        ]);

    public Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(string serial, CancellationToken ct = default)
    {
        var apps = Seed
            .Select(s => new InstalledApp
            {
                PackageName = s.Package,
                Label = s.Label,
                Type = s.Type,
                State = _states[s.Package],
                ApkPath = $"/data/app/{s.Package}/base.apk"
            })
            .ToList();
        return Task.FromResult<IReadOnlyList<InstalledApp>>(apps);
    }

    public Task UninstallForUserAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.UninstalledForUser);

    public Task ReinstallAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.Enabled);

    public Task DisableAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.Disabled);

    public Task EnableAsync(string serial, string packageName, CancellationToken ct = default)
        => Set(packageName, AppState.Enabled);

    public Task TrimCachesAsync(string serial, CancellationToken ct = default) => Task.CompletedTask;

    public Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(new BatteryReport
        {
            LevelPercent = 83,
            TemperatureDeciCelsius = 298,
            Status = "Discharging",
            Health = "Good",
            Technology = "Li-ion",
            VoltageMilliVolts = 4187
        });

    public Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(new StorageReport
        {
            TotalBytes = 128L * 1024 * 1024 * 1024,
            UsedBytes = 86L * 1024 * 1024 * 1024,
            FreeBytes = 42L * 1024 * 1024 * 1024
        });

    public Task<MemoryReport> GetMemoryAsync(string serial, CancellationToken ct = default)
        => Task.FromResult(new MemoryReport
        {
            TotalBytes = 8L * 1024 * 1024 * 1024,
            AvailableBytes = 4900L * 1024 * 1024
        });

    private Task Set(string packageName, AppState state)
    {
        if (_states.ContainsKey(packageName))
            _states[packageName] = state;
        return Task.CompletedTask;
    }

    private static readonly (string Package, string Label, AppType Type, AppState State)[] Seed =
    [
        ("com.facebook.katana", "Facebook", AppType.User, AppState.Enabled),
        ("com.facebook.appmanager", "App Manager", AppType.System, AppState.Enabled),
        ("com.netflix.mediaclient", "Netflix", AppType.User, AppState.Enabled),
        ("com.netflix.partner.activation", "Netflix Activation", AppType.System, AppState.Enabled),
        ("com.microsoft.skydrive", "OneDrive", AppType.User, AppState.Enabled),
        ("com.microsoft.office.officehubrow", "Microsoft 365", AppType.User, AppState.Disabled),
        ("com.google.android.apps.tachyon", "Google Meet", AppType.System, AppState.Enabled),
        ("com.google.android.googlequicksearchbox", "Google", AppType.System, AppState.Enabled),
        ("com.android.chrome", "Chrome", AppType.System, AppState.Enabled),
        ("com.spotify.music", "Spotify", AppType.User, AppState.Enabled),
        ("com.whatsapp", "WhatsApp", AppType.User, AppState.Enabled),
        ("com.samsung.android.bixby.agent", "Bixby", AppType.System, AppState.UninstalledForUser),
        ("com.miui.analytics", "MIUI Analytics", AppType.System, AppState.Enabled),
        ("com.miui.msa.global", "MIUI System Ads", AppType.System, AppState.Enabled),
        ("com.android.vending", "Play Store", AppType.System, AppState.Enabled),
        ("com.android.systemui", "System UI", AppType.System, AppState.Enabled),
        ("com.android.settings", "Settings", AppType.System, AppState.Enabled),
        ("com.android.phone", "Phone", AppType.System, AppState.Enabled),
    ];
}
