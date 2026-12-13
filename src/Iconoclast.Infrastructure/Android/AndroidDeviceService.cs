using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;
using Iconoclast.Infrastructure.Adb;

namespace Iconoclast.Infrastructure.Android;

internal sealed class AndroidDeviceService : IDeviceService
{
    private readonly IAdb _adb;

    public AndroidDeviceService(IAdb adb) => _adb = adb;

    public async Task<IReadOnlyList<Device>> GetDevicesAsync(CancellationToken ct = default)
    {
        var raw = await _adb.ListDevicesAsync(ct);
        var result = new List<Device>(raw.Count);

        foreach (var d in raw)
        {
            var state = MapState(d.State);
            if (state != DeviceConnectionState.Online)
            {
                result.Add(new Device { Serial = d.Serial, Model = d.Model, State = state });
                continue;
            }

            var props = AndroidOutputParser.ParseGetProp(await _adb.ShellAsync(d.Serial, "getprop", ct));
            result.Add(new Device
            {
                Serial = d.Serial,
                Manufacturer = Prop(props, "ro.product.manufacturer"),
                Model = Prop(props, "ro.product.model") ?? d.Model,
                AndroidVersion = Prop(props, "ro.build.version.release"),
                SdkLevel = int.TryParse(Prop(props, "ro.build.version.sdk"), out var sdk) ? sdk : null,
                State = state
            });
        }

        return result;
    }

    public async Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(string serial, CancellationToken ct = default)
    {
        var installed = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages", ct));
        var paths = AndroidOutputParser.ParsePackagePaths(await _adb.ShellAsync(serial, "pm list packages -f", ct));
        var system = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages -s", ct));
        var disabled = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages -d", ct));
        var known = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages -u", ct));

        var apps = new List<InstalledApp>();
        foreach (var pkg in known)
        {
            var isInstalled = installed.Contains(pkg);
            var state = !isInstalled
                ? AppState.UninstalledForUser
                : disabled.Contains(pkg) ? AppState.Disabled : AppState.Enabled;

            apps.Add(new InstalledApp
            {
                PackageName = pkg,
                ApkPath = paths.GetValueOrDefault(pkg),
                Type = system.Contains(pkg) ? AppType.System : AppType.User,
                State = state
            });
        }

        return apps
            .OrderBy(a => a.Type)
            .ThenBy(a => a.PackageName, StringComparer.Ordinal)
            .ToList();
    }

    public Task UninstallForUserAsync(string serial, string packageName, CancellationToken ct = default)
        => RunExpectAsync(serial, $"pm uninstall -k --user 0 {packageName}", "Success", "Uninstall", ct);

    public Task ReinstallAsync(string serial, string packageName, CancellationToken ct = default)
        => RunExpectAsync(serial, $"cmd package install-existing {packageName}", "installed", "Reinstall", ct);

    public Task DisableAsync(string serial, string packageName, CancellationToken ct = default)
        => RunExpectAsync(serial, $"pm disable-user --user 0 {packageName}", "disabled", "Disable", ct);

    public Task EnableAsync(string serial, string packageName, CancellationToken ct = default)
        => RunExpectAsync(serial, $"pm enable {packageName}", "enabled", "Enable", ct);

    public async Task TrimCachesAsync(string serial, CancellationToken ct = default)
        => await _adb.ShellAsync(serial, "pm trim-caches 9999999999999", ct);

    public async Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default)
        => AndroidOutputParser.ParseBattery(await _adb.ShellAsync(serial, "dumpsys battery", ct));

    public async Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default)
        => AndroidOutputParser.ParseDf(await _adb.ShellAsync(serial, "df /data", ct));

    public async Task<MemoryReport> GetMemoryAsync(string serial, CancellationToken ct = default)
        => AndroidOutputParser.ParseMemInfo(await _adb.ShellAsync(serial, "cat /proc/meminfo", ct));

    public Task<string> RunShellAsync(string serial, string command, CancellationToken ct = default)
        => _adb.ShellAsync(serial, command, ct);

    public async Task<IReadOnlyList<RemoteFile>> ListDirectoryAsync(string serial, string path, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(path) ? "/" : path;
        var output = await _adb.ShellAsync(serial, $"ls -1Ap \"{normalized}\"", ct);
        var basePath = normalized == "/" ? string.Empty : normalized.TrimEnd('/');

        return AndroidOutputParser.ParseLsNames(output)
            .Select(e => new RemoteFile
            {
                Name = e.Name,
                Path = $"{basePath}/{e.Name}",
                IsDirectory = e.IsDirectory
            })
            .OrderByDescending(f => f.IsDirectory)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task RunExpectAsync(string serial, string command, string successMarker, string operation, CancellationToken ct)
    {
        var output = (await _adb.ShellAsync(serial, command, ct)).Trim();
        if (output.Contains(successMarker, StringComparison.OrdinalIgnoreCase))
            return;

        var reason = string.IsNullOrWhiteSpace(output) ? "no response from device" : output;
        throw new AdbException($"{operation} failed: {reason}");
    }

    private static DeviceConnectionState MapState(string adbState) => adbState switch
    {
        "Online" => DeviceConnectionState.Online,
        "Unauthorized" => DeviceConnectionState.Unauthorized,
        "Offline" => DeviceConnectionState.Offline,
        _ => DeviceConnectionState.Unknown
    };

    private static string? Prop(Dictionary<string, string> props, string key)
        => props.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
}
