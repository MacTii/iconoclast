using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;
using Iconoclast.Infrastructure.Adb;
using Iconoclast.Infrastructure.Android.Icons;

namespace Iconoclast.Infrastructure.Android;

internal sealed partial class AndroidDeviceService : IDeviceService
{
    private readonly IAdb _adb;
    private readonly ApkAppearanceReader _appearance;

    public AndroidDeviceService(IAdb adb)
    {
        _adb = adb;
        _appearance = new ApkAppearanceReader(adb);
    }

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
        // -u includes apps uninstalled for the user: their APK stays on the device (that is what
        // makes the uninstall reversible), so they keep a path for sizes, names and icons.
        var paths = AndroidOutputParser.ParsePackagePaths(await _adb.ShellAsync(serial, "pm list packages -f -u", ct));
        var system = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages -s", ct));
        var disabled = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages -d", ct));
        var known = AndroidOutputParser.ParsePackageNames(await _adb.ShellAsync(serial, "pm list packages -u", ct));
        // pm has no filter for "disabled until used", so it is read from the package dump, which
        // takes a second or more; skipped when nothing is disabled anyway.
        HashSet<string> sleeping = disabled.Count == 0
            ? []
            : AndroidOutputParser.ParseDisabledUntilUsed(await _adb.ShellAsync(serial,
                "dumpsys package packages | grep -E '^  Package \\[|^    User 0: .* enabled=4'", ct));

        var apps = new List<InstalledApp>();
        foreach (var pkg in known)
        {
            var apkPath = paths.GetValueOrDefault(pkg);
            // `pm list packages` also leaves out packages whose APK is unreadable, so "not listed"
            // only means "uninstalled for the user" when the APK is still there to restore from.
            var state = installed.Contains(pkg)
                ? sleeping.Contains(pkg) ? AppState.Sleeping
                : disabled.Contains(pkg) ? AppState.Disabled
                : AppState.Enabled
                : apkPath is null ? AppState.ApkMissing : AppState.UninstalledForUser;

            apps.Add(new InstalledApp
            {
                PackageName = pkg,
                ApkPath = apkPath,
                Type = system.Contains(pkg) ? AppType.System : AppType.User,
                State = state
            });
        }

        var sizes = await FetchApkSizesAsync(serial, apps.Where(a => a.ApkPath is not null).Select(a => a.ApkPath!).ToList(), ct);
        var storage = await FetchStorageAsync(serial, ct);

        return apps
            .Select(a => a.ApkPath is { } p && sizes.TryGetValue(p, out var size) ? a with { SizeBytes = size } : a)
            .Select(a => storage.TryGetValue(a.PackageName, out var s) ? a with { DataBytes = s.Data, CacheBytes = s.Cache } : a)
            .OrderBy(a => a.Type)
            .ThenBy(a => a.PackageName, StringComparer.Ordinal)
            .ToList();
    }

    // APK (code) size via a batched stat. Best-effort: on any failure the apps keep a null size.
    private async Task<Dictionary<string, long>> FetchApkSizesAsync(string serial, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var batch in Shell.Batches(paths, Shell.Quote))
        {
            var quoted = string.Join(' ', batch.Select(Shell.Quote));
            try
            {
                var output = await _adb.ShellAsync(serial, $"stat -c '%s|%n' {quoted}", ct);
                var sizes = output.Contains("stat: not found", StringComparison.Ordinal)
                    ? AndroidOutputParser.ParseToolboxSizes(await _adb.ShellAsync(serial, $"ls -l {quoted}", ct), batch)
                    : AndroidOutputParser.ParseStatSizes(output);
                foreach (var (path, size) in sizes)
                    result[path] = size;
            }
            catch
            {
                // leave these sizes unknown
            }
        }
        return result;
    }

    // Data and cache per app come from the system's periodic storage scan, so they can lag a few
    // hours behind; good enough to spot the heavy apps. Best-effort, like the APK sizes.
    private async Task<Dictionary<string, (long Data, long Cache)>> FetchStorageAsync(string serial, CancellationToken ct)
    {
        try
        {
            return AndroidOutputParser.ParseDiskStats(await _adb.ShellAsync(serial, "dumpsys diskstats", ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The ADB client throws its own exception types; any of them just means "unknown".
            return [];
        }
    }

    public async Task UninstallForUserAsync(string serial, string packageName, CancellationToken ct = default)
    {
        // Removing is only offered because it can be undone, and old Android cannot bring an app back.
        var canRestore = await _adb.ShellAsync(serial,
            "[ \"$(getprop ro.build.version.sdk)\" -ge 26 ] && echo install-existing || cmd package help 2>&1", ct);
        if (!canRestore.Contains("install-existing", StringComparison.Ordinal))
            throw new AdbException("This Android version cannot bring a removed app back, so nothing was removed. Use Disable instead: it can be undone.");

        await RunExpectAsync(serial, $"pm uninstall -k --user 0 {Shell.Package(packageName)}", "Success", "Uninstall", ct);
    }

    private async Task<string> DumpPackagesAsync(string serial, CancellationToken ct)
    {
        var output = await _adb.ShellAsync(serial, "dumpsys package packages", ct);
        return output.Contains(PackageDumpParser.LegacyGrants, StringComparison.Ordinal)
            ? output + "\n" + await _adb.ShellAsync(serial, "dumpsys package shared-users", ct)
            : output;
    }

    private async Task<Dictionary<int, IReadOnlyList<string>>> GetPackageUidsAsync(string serial, CancellationToken ct)
    {
        var uids = AndroidOutputParser.ParsePackageUids(await _adb.ShellAsync(serial, "pm list packages -U", ct));
        // Older Android does not know -U.
        return uids.Count > 0
            ? uids
            : AndroidOutputParser.ParsePackageDumpUids(await _adb.ShellAsync(serial, "dumpsys package packages", ct));
    }

    public async Task ReinstallAsync(string serial, string packageName, CancellationToken ct = default)
    {
        await RunExpectAsync(serial, $"cmd package install-existing {Shell.Package(packageName)}", "installed", "Reinstall", ct);
        // install-existing reports "installed for user: 0" even when the phone no longer has the APK
        // (a removed user app); only an APK path proves the app is really back.
        var paths = AndroidOutputParser.ParsePmPath(await _adb.ShellAsync(serial, $"pm path {Shell.Package(packageName)}", ct));
        if (paths.Count == 0)
            throw new AdbException($"{packageName} could not be restored: the phone no longer has its APK. "
                                   + "Install it again from Google Play or from an APK backup.");
    }

    public Task DisableAsync(string serial, string packageName, CancellationToken ct = default)
        => RunExpectAsync(serial, $"pm disable-user --user 0 {Shell.Package(packageName)}", "disabled", "Disable", ct);

    public Task EnableAsync(string serial, string packageName, CancellationToken ct = default)
        => RunExpectAsync(serial, $"pm enable {Shell.Package(packageName)}", "enabled", "Enable", ct);

    public async Task SetPermissionAsync(string serial, string packageName, string permission, bool granted, CancellationToken ct = default)
    {
        var verb = granted ? "grant" : "revoke";
        var output = (await _adb.ShellAsync(serial,
            $"pm {verb} {Shell.Package(packageName)} {Shell.Permission(permission)}", ct)).Trim();

        // pm grant/revoke print nothing on success, and an exception trace or message otherwise.
        if (output.Length > 0)
            throw new AdbException($"Could not {verb} {permission}: {ExceptionMessage(output)}");
    }

    public async Task InstallAsync(string serial, IReadOnlyList<string> localApks, string? installer = null, CancellationToken ct = default)
    {
        if (localApks.Count == 0)
            throw new ArgumentException("No APK to install.", nameof(localApks));

        var output = await _adb.InstallAsync(serial, localApks, installer is null ? null : Shell.Package(installer), ct);
        if (AndroidOutputParser.ParseInstallFailure(output) is { } failure)
            throw new AdbException($"Install failed: {failure}");
    }

    public async Task UninstallAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var output = (await _adb.ShellAsync(serial, $"pm uninstall {Shell.Package(packageName)}", ct)).Trim();
        if (!output.StartsWith("Success", StringComparison.Ordinal))
            throw new AdbException($"Could not uninstall {packageName}: {FirstLine(output)}");
    }

    public async Task ForceStopAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var output = (await _adb.ShellAsync(serial, $"am force-stop {Shell.Package(packageName)}", ct)).Trim();
        if (output.Length > 0)
            throw new AdbException($"Could not stop {packageName}: {FirstLine(output)}");
    }

    private static string FirstLine(string text) => text.Split('\n')[0].Trim();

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

    public Task<IReadOnlyList<RemoteFileStat>> ListFilesAsync(string serial, string directory, CancellationToken ct = default)
        => FindFilesAsync(serial, directory.TrimEnd('/'), "-type f -not -path '*/.*'", "-lR", ct);

    public Task<IReadOnlyList<RemoteFileStat>> ListFolderFilesAsync(string serial, string directory, CancellationToken ct = default)
        => FindFilesAsync(serial, directory.TrimEnd('/'), "-maxdepth 1 -type f -not -name '.*'", "-l", ct);

    private async Task<IReadOnlyList<RemoteFileStat>> FindFilesAsync(
        string serial, string directory, string findFilter, string lsFlags, CancellationToken ct)
    {
        var quoted = Shell.Quote(directory + "/");
        var files = AndroidOutputParser.ParseStatLines(
            await _adb.ShellAsync(serial, $"find {quoted} {findFilter} -exec stat -c '%s|%Y|%n' {{}} + 2>/dev/null", ct));
        if (files.Count == 0)
        {
            // Android 4 has neither find nor stat, which looks just like an empty folder. Its ls gives
            // times in the phone's own zone, so that is printed first.
            var listing = await _adb.ShellAsync(serial,
                $"type find >/dev/null 2>&1 || {{ getprop persist.sys.timezone; ls {lsFlags} {quoted} 2>/dev/null; }}", ct);
            files = AndroidOutputParser.ParseToolboxListing(listing, directory);
        }
        return files.Select(f => new RemoteFileStat(f.Path, f.Bytes, f.Modified)).ToList();
    }

    public async Task RestoreFileDetailsAsync(string serial, string remotePath, DateTimeOffset modified, CancellationToken ct = default)
    {
        // toybox touch takes a plain date and reads it in the shell's zone, so the zone is pinned to UTC.
        var stamp = modified.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        await _adb.ShellAsync(serial, $"TZ=UTC touch -m -d {stamp} {Shell.Quote(remotePath)}", ct);
        // Newer Android indexes files written over adb by itself; older versions need to be told.
        await _adb.ShellAsync(serial,
            $"am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d {Shell.Quote("file://" + remotePath)} >/dev/null 2>&1", ct);
    }

    public Task PullFilesAsync(string serial, IReadOnlyList<string> remotePaths, string localDirectory, CancellationToken ct = default)
        => _adb.PullManyAsync(serial, remotePaths, localDirectory, ct);

    public Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
        => _adb.PullAsync(serial, remotePath, localPath, ct);

    public Task PushAsync(string serial, string localPath, string remoteDirectory, CancellationToken ct = default)
        => _adb.PushAsync(serial, localPath, remoteDirectory, ct);

    public async Task PushFilesAsync(string serial, IReadOnlyList<string> localPaths, string remoteDirectory, CancellationToken ct = default)
    {
        var directory = remoteDirectory.TrimEnd('/');
        // Without the folder, adb would write a single file under the folder's name.
        var output = (await _adb.ShellAsync(serial, $"mkdir -p {Shell.Quote(directory)}", ct)).Trim();
        if (output.Length > 0)
            throw new AdbException($"Could not create {directory} on the phone: {FirstLine(output)}");

        await _adb.PushManyAsync(serial, localPaths, directory + "/", ct);

        await UpdateGalleryAsync(serial, localPaths.Select(p => $"{directory}/{Path.GetFileName(p)}"), ct);
    }

    // Android 11 and later notice files added or deleted over adb by themselves; older versions must be
    // told about each one, or new photos stay out of the gallery and deleted ones linger as blanks.
    private async Task UpdateGalleryAsync(string serial, IEnumerable<string> remotePaths, CancellationToken ct)
    {
        if (await GetSdkAsync(serial, ct) >= 30)
            return;
        foreach (var batch in Shell.Batches(remotePaths, ScanCommand))
            await _adb.ShellAsync(serial, string.Join("; ", batch.Select(ScanCommand)), ct);

        static string ScanCommand(string path) => "am broadcast -a android.intent.action.MEDIA_SCANNER_SCAN_FILE -d "
            + Shell.Quote("file://" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString))) + " >/dev/null 2>&1";
    }

    private const string ScreenshotRemote = "/sdcard/iconoclast_screen.png";
    private const string RecordingRemote = "/sdcard/iconoclast_rec.mp4";

    public async Task CaptureScreenshotAsync(string serial, string localPath, CancellationToken ct = default)
    {
        await _adb.ShellAsync(serial, $"screencap -p {ScreenshotRemote}", ct);
        await _adb.PullAsync(serial, ScreenshotRemote, localPath, ct);
        try { await _adb.ShellAsync(serial, $"rm -f {ScreenshotRemote}", ct); } catch { /* best effort */ }
    }

    public IAsyncEnumerable<string> StreamLogcatAsync(string serial, CancellationToken ct = default)
        => _adb.StreamLogcatAsync(serial, ct);

    public Task StartScreenRecordingAsync(string serial, CancellationToken ct = default)
        => _adb.StartScreenRecordAsync(serial, RecordingRemote, ct);

    public async Task StopScreenRecordingAsync(string serial, string localPath, CancellationToken ct = default)
    {
        await _adb.StopScreenRecordAsync(serial, ct);
        await _adb.PullAsync(serial, RecordingRemote, localPath, ct);
        try { await _adb.ShellAsync(serial, $"rm -f {RecordingRemote}", ct); } catch { /* best effort */ }
    }

    public async Task<DataUsage> GetDataUsageAsync(string serial, DateTimeOffset since, CancellationToken ct = default)
    {
        var traffic = AndroidOutputParser.ParseNetstatsUid(await _adb.ShellAsync(serial, "dumpsys netstats --full --uid", ct), since);
        var uids = await GetPackageUidsAsync(serial, ct);
        var restricted = AndroidOutputParser.ParseUidList(
            await _adb.ShellAsync(serial, "cmd netpolicy list restrict-background-blacklist", ct));
        return new DataUsage(since, traffic) { PackagesByUid = uids, BackgroundRestricted = restricted };
    }

    public async Task SetBackgroundDataRestrictedAsync(string serial, string packageName, bool restricted, CancellationToken ct = default)
    {
        // The uid is looked up now rather than stored: reinstalling an app can give it a new one.
        var uids = await GetPackageUidsAsync(serial, ct);
        var uid = uids.Where(kv => kv.Value.Contains(packageName)).Select(kv => (int?)kv.Key).Min()
                  ?? throw new AdbException($"{packageName} is not installed.");

        var verb = restricted ? "add" : "remove";
        var output = (await _adb.ShellAsync(serial, $"cmd netpolicy {verb} restrict-background-blacklist {uid}", ct)).Trim();
        // Prints nothing on success; anything else is an error or usage text.
        if (output.Length > 0)
            throw new AdbException($"Could not change background data for {packageName}: {FirstLine(output)}");
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>> GetRecentAccessAsync(
        string serial, CancellationToken ct = default)
    {
        var uses = AndroidOutputParser.ParseAppOps(await _adb.ShellAsync(serial, "dumpsys appops", ct));
        return uses.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<PrivacyCategory, TimeSpan>)kv.Value, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<SpecialAccessGrant>> GetSpecialAccessAsync(
        string serial, IReadOnlyCollection<string> packages, CancellationToken ct = default)
    {
        Task<string> Run(string command) => _adb.ShellAsync(serial, command, ct);
        var wanted = packages.ToHashSet(StringComparer.Ordinal);
        var grants = new List<SpecialAccessGrant>();

        void AddServices(IEnumerable<string> holders, SpecialAccessKind kind) =>
            grants.AddRange(holders.Where(wanted.Contains).Select(p => new SpecialAccessGrant(p, kind)));
        AddServices(AndroidOutputParser.ParseComponentList(await Run("settings get secure enabled_accessibility_services")),
            SpecialAccessKind.Accessibility);
        AddServices(AndroidOutputParser.ParseComponentList(await Run("settings get secure enabled_notification_listeners")),
            SpecialAccessKind.NotificationAccess);
        AddServices(AndroidOutputParser.ParseDeviceAdmins(await Run("dumpsys device_policy")), SpecialAccessKind.DeviceAdmin);

        // Only an app that asks for the permission can be given the op, so only those are queried:
        // a few dozen `appops get` calls instead of one per app and op.
        var permissions = PackageDumpParser.ParseAll(await DumpPackagesAsync(serial, ct));
        var candidates = (
            from package in wanted
            let details = permissions.GetValueOrDefault(package)
            where details is not null
            from entry in SpecialAccessKinds.AppOps
            let permission = details.Permissions.FirstOrDefault(p => p.Name == entry.Value.Permission)
            where permission is not null
            select (Package: package, Kind: entry.Key, Op: entry.Value.AppOp, permission.Granted)).ToList();

        var states = new Dictionary<(string Package, string Op), AppOpState>();
        var queries = candidates.Select(c => $"echo '@{Shell.Package(c.Package)} {c.Op}'; appops get {c.Package} {c.Op} 2>&1");
        foreach (var batch in Shell.Batches(queries, q => q))
        {
            foreach (var (key, state) in AndroidOutputParser.ParseAppOpQueries(await Run(string.Join("; ", batch))))
                states[key] = state;
        }

        foreach (var c in candidates)
        {
            var state = states.GetValueOrDefault((c.Package, c.Op)) ?? new AppOpState("default", false, null);
            // "default" hands the decision to the permission; any other mode than allow refuses it.
            var holds = state.Mode == "allow" || (state.Mode == "default" && c.Granted);
            if (holds)
                grants.Add(new SpecialAccessGrant(c.Package, c.Kind)
                {
                    AppOp = c.Op,
                    Mode = state.Mode,
                    IsUidMode = state.IsUidMode,
                    LastUsed = state.LastUsed
                });
        }
        return grants;
    }

    public async Task SetAppOpAsync(string serial, string packageName, string appOp, string mode, bool forUid, CancellationToken ct = default)
    {
        if (!AppOpWordPattern().IsMatch(appOp) || !AppOpWordPattern().IsMatch(mode))
            throw new ArgumentException($"Not an app op and mode: \"{appOp} {mode}\".");
        var uid = forUid ? "--uid " : "";
        var output = (await _adb.ShellAsync(serial, $"appops set {uid}{Shell.Package(packageName)} {appOp} {mode}", ct)).Trim();
        if (output.Contains("appops: not found", StringComparison.Ordinal))
            throw new AdbException("This Android version does not let a computer change this access.");
        // Prints nothing on success; anything else is an error or usage text.
        if (output.Length > 0)
            throw new AdbException($"Could not change {appOp} for {packageName}: {ExceptionMessage(output)}");
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetBootReceiversAsync(string serial, CancellationToken ct = default)
    {
        // LOCKED_BOOT_COMPLETED reaches apps before the first unlock, so it counts as starting at boot too.
        var output = await _adb.ShellAsync(serial,
            "cmd package query-receivers --brief -a android.intent.action.BOOT_COMPLETED 2>&1; " +
            "cmd package query-receivers --brief -a android.intent.action.LOCKED_BOOT_COMPLETED 2>&1", ct);
        if (output.Contains("cmd: not found", StringComparison.Ordinal))
            output = AndroidOutputParser.ReceiversInDump(await _adb.ShellAsync(serial, "dumpsys package r", ct), "android.intent.action.BOOT_COMPLETED");
        return AndroidOutputParser.ParseReceivers(output)
            .ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.Ordinal);
    }

    public async Task SetComponentsEnabledAsync(string serial, IReadOnlyList<string> components, bool enabled, CancellationToken ct = default)
    {
        var verb = enabled ? "enable" : "disable";
        foreach (var component in components)
        {
            var parts = component.Split('/', 2);
            if (parts.Length != 2 || !ClassNamePattern().IsMatch(parts[1]))
                throw new ArgumentException($"Not an app component: \"{component}\".");
            var output = await _adb.ShellAsync(serial, $"pm {verb} {Shell.Package(parts[0])}/{parts[1]}", ct);
            // Success reads "Component {…} new state: disabled"; a refusal is an exception trace.
            if (output.Contains("new state", StringComparison.Ordinal))
                continue;
            // Newer Android (seen on 16) lets adb switch components only in debuggable apps. Checked on
            // the first component, so a refusal leaves the app as it was.
            if (output.Contains("Shell cannot change component state", StringComparison.Ordinal))
                throw new NotSupportedException(
                    "This phone does not let a computer switch off an app's start-up. Set the app's battery use to Restricted in its settings on the phone instead.");
            throw new AdbException($"Could not {verb} {component}: {ExceptionMessage(output)}");
        }
    }

    public async Task OpenAppSettingsAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var output = await _adb.ShellAsync(serial,
            $"am start -a android.settings.APPLICATION_DETAILS_SETTINGS -d package:{Shell.Package(packageName)} 2>&1", ct);
        if (output.Contains("Error", StringComparison.Ordinal))
            throw new AdbException($"The phone could not open the app's settings: {FirstLine(output)}");
    }

    // A shell command that throws prints "Exception occurred while executing 'x':", then the
    // exception's own line ("java.lang.SecurityException: <message>"), then the stack.
    private static string ExceptionMessage(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var exception = lines.FirstOrDefault(l => l.Contains("Exception: ", StringComparison.Ordinal));
        return exception is null ? lines.FirstOrDefault() ?? "" : exception[(exception.IndexOf("Exception: ", StringComparison.Ordinal) + 11)..];
    }

    public async Task OpenSettingsAsync(string serial, string intentAction, CancellationToken ct = default)
    {
        var output = await _adb.ShellAsync(serial, $"am start -a {Shell.Permission(intentAction)} 2>&1", ct);
        if (output.Contains("Error", StringComparison.Ordinal))
            throw new AdbException($"The phone could not open that Settings page: {FirstLine(output)}");
    }

    [GeneratedRegex(@"^[A-Za-z_]+$")]
    private static partial Regex AppOpWordPattern();

    // "Receiver" or ".sub.Receiver$Inner" after the package's slash.
    [GeneratedRegex(@"^\.?[A-Za-z0-9_$]+(\.[A-Za-z0-9_$]+)*$")]
    private static partial Regex ClassNamePattern();

    public async Task<BatteryUsage> GetBatteryUsageAsync(string serial, CancellationToken ct = default)
    {
        // Android 4 measures times but does not estimate what each app drained.
        if (await GetSdkAsync(serial, ct) < 21)
            throw new AdbException("this Android version does not record battery use per app.");
        var usage = AndroidOutputParser.ParseBatteryStats(await _adb.ShellAsync(serial, "dumpsys batterystats --charged", ct));
        var uids = await GetPackageUidsAsync(serial, ct);
        var exemptions = AndroidOutputParser.ParseUserDozeExemptions(await _adb.ShellAsync(serial, "dumpsys deviceidle whitelist", ct));
        return usage with { PackagesByUid = uids, UserDozeExemptions = exemptions };
    }

    public async Task<AppActivity> GetAppActivityAsync(string serial, CancellationToken ct = default)
    {
        var sinceLastUse = AndroidOutputParser.ParseAppIdle(await _adb.ShellAsync(serial, "dumpsys usagestats", ct));
        var launchable = AndroidOutputParser.ParseLauncherPackages(await _adb.ShellAsync(serial,
            "cmd package query-activities --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER 2>&1", ct));
        if (sinceLastUse.Count == 0 && launchable is null)
            throw new AdbException("this Android version does not record when apps were last used.");
        var packages = PackageDumpParser.ParseAll(await DumpPackagesAsync(serial, ct));
        return new AppActivity(sinceLastUse)
        {
            Launchable = launchable,
            FirstInstalled = packages
                .Where(p => p.Value.FirstInstalled is not null)
                .ToDictionary(p => p.Key, p => p.Value.FirstInstalled!.Value, StringComparer.Ordinal)
        };
    }

    public async Task<MemoryUse> GetMemoryUseAsync(string serial, CancellationToken ct = default)
    {
        // dumpsys gives a service 10 s by default, and measuring every process takes longer than
        // that on a slow phone; Android 7 and older know no -t, and no time limit either.
        var output = await _adb.ShellAsync(serial, "dumpsys -t 60 meminfo", ct);
        if (output.Contains("Can't find service", StringComparison.Ordinal))
            output = await _adb.ShellAsync(serial, "dumpsys meminfo", ct);
        return AndroidOutputParser.ParseMemoryUse(output)
               ?? throw new AdbException($"The phone did not report its memory use: {FirstLine(output.Trim())}");
    }

    private const string SharedStorage = "/sdcard/";
    private const string ThumbnailCache = "/sdcard/DCIM/.thumbnails";
    private const string LargeFileThreshold = "+25M";
    private const long LargeFileBytes = 25L * 1024 * 1024;

    public async Task<CleanupReport> GetCleanupReportAsync(string serial, CancellationToken ct = default)
    {
        Task<string> Shell(string command) => _adb.ShellAsync(serial, command, ct);

        var folders = AndroidOutputParser.ParseDu(await Shell($"du -k -d 1 {SharedStorage} 2>/dev/null"))
            .Where(f => f.Path.TrimEnd('/') != SharedStorage.TrimEnd('/'))
            .OrderByDescending(f => f.Bytes)
            .ToList();

        // Android/ holds apps' own files (maps, game data, media caches): deleting them there breaks
        // or silently re-downloads the app, so those are cleared through the app instead.
        const string outsideAppFolders = $"-not -path '{SharedStorage}Android/*'";
        const string stat = "-exec stat -c '%s|%Y|%n' {} + 2>/dev/null";
        var installers = AndroidOutputParser.ParseStatLines(
            await Shell($"find {SharedStorage} -type f -iname '*.apk' {outsideAppFolders} {stat}"));
        var large = AndroidOutputParser.ParseStatLines(
            await Shell($"find {SharedStorage} -type f -size {LargeFileThreshold} {outsideAppFolders} {stat}"));

        // Without find (Android 4) both searches come back empty, so everything is listed and filtered here.
        if ((await Shell("type find >/dev/null 2>&1 || echo missing")).Contains("missing", StringComparison.Ordinal))
        {
            var all = (await ListFilesAsync(serial, SharedStorage, ct))
                .Where(f => !f.Path.StartsWith($"{SharedStorage}Android/", StringComparison.Ordinal))
                .Select(f => (f.Path, f.Bytes, f.Modified))
                .ToList();
            installers = all.Where(f => f.Path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)).ToList();
            large = all.Where(f => f.Bytes > LargeFileBytes).ToList();
        }

        var installed = AndroidOutputParser.ParsePackageNames(await Shell("pm list packages")).ToHashSet(StringComparer.Ordinal);
        var installerCandidates = new List<CleanupCandidate>();
        foreach (var file in installers)
        {
            var package = await ReadApkPackageAsync(serial, file.Path, ct);
            installerCandidates.Add(new CleanupCandidate(file.Path, file.Bytes, file.Modified, CleanupKind.Installer,
                ApkPackage: package, ApkInstalled: package is null ? null : installed.Contains(package)));
        }

        var candidates = installerCandidates
            .Concat(large.Where(f => !installers.Any(i => i.Path == f.Path))
                .Select(f => new CleanupCandidate(f.Path, f.Bytes, f.Modified, CleanupKind.LargeFile)))
            .ToList();

        var thumbnails = AndroidOutputParser.ParseDu(await Shell($"du -sk {ThumbnailCache} 2>/dev/null")).FirstOrDefault();
        if (thumbnails is { Bytes: > 0 })
            candidates.Add(new CleanupCandidate(ThumbnailCache, thumbnails.Bytes, null, CleanupKind.ThumbnailCache, IsDirectory: true));

        return new CleanupReport(folders, candidates.OrderByDescending(c => c.Bytes).ToList());
    }

    // Only the manifest is fetched (a few KB), not the whole APK.
    private async Task<string?> ReadApkPackageAsync(string serial, string path, CancellationToken ct)
    {
        try
        {
            return await RemoteApkArchive.OpenAsync(_adb, serial, path, ct) is { } archive &&
                   await archive.ReadAsync("AndroidManifest.xml", ct) is { } bytes &&
                   ApkManifest.Parse(bytes) is { } manifest
                ? ApkManifest.Package(manifest)
                : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default)
    {
        // rm -rf on a mangled path is unrecoverable, so only absolute paths below the root pass.
        var trimmed = remotePath.TrimEnd('/');
        if (!trimmed.StartsWith('/') || trimmed.Length < 2)
            throw new ArgumentException($"Refusing to delete \"{remotePath}\".", nameof(remotePath));

        var flag = isDirectory ? "-rf" : "-f";
        var output = (await _adb.ShellAsync(serial, $"rm {flag} {Shell.Quote(trimmed)}", ct)).Trim();

        // rm is silent on success; any output here signals a failure (permission, read-only, …).
        if (output.Length > 0)
            throw new AdbException($"Delete failed: {output}");

        if (!isDirectory)
            await UpdateGalleryAsync(serial, [trimmed], ct);
    }

    public async Task<IReadOnlyList<DeviceSpec>> GetSpecificationAsync(string serial, CancellationToken ct = default)
    {
        var props = AndroidOutputParser.ParseGetProp(await _adb.ShellAsync(serial, "getprop", ct));
        var resolution = AndroidOutputParser.ValueAfterColon(await _adb.ShellAsync(serial, "wm size", ct));
        var density = AndroidOutputParser.ValueAfterColon(await _adb.ShellAsync(serial, "wm density", ct));
        // Android 4 has neither uname nor nproc.
        var kernel = (await _adb.ShellAsync(serial, "uname -r", ct)).Trim();
        if (kernel.Contains("not found", StringComparison.Ordinal))
            kernel = AndroidOutputParser.ParseKernel(await _adb.ShellAsync(serial, "cat /proc/version", ct)) ?? "";
        var uptime = AndroidOutputParser.ParseUptimeSeconds(await _adb.ShellAsync(serial, "cat /proc/uptime", ct));
        var selinux = (await _adb.ShellAsync(serial, "getenforce", ct)).Trim();
        int? cores = int.TryParse((await _adb.ShellAsync(serial, "nproc", ct)).Trim(), out var n) && n > 0
            ? n
            : AndroidOutputParser.ParseCpuCount(await _adb.ShellAsync(serial, "cat /sys/devices/system/cpu/present", ct));
        var batteryDump = await _adb.ShellAsync(serial, "dumpsys battery", ct);

        string? BatteryField(string key)
        {
            foreach (var line in batteryDump.Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase))
                    return t[(key.Length + 1)..].Trim();
            }
            return null;
        }

        string? Prop(params string[] keys)
        {
            foreach (var key in keys)
                if (props.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v))
                    return v;
            return null;
        }

        var soc = Prop("ro.soc.model") is { } model
            ? $"{Prop("ro.soc.manufacturer")} {model}".Trim()
            : Prop("ro.board.platform", "ro.hardware");

        var secureBoot = Prop("ro.boot.flash.locked") switch
        {
            "1" => "Locked",
            "0" => "Unlocked",
            _ => Prop("ro.boot.verifiedbootstate") switch
            {
                "green" => "Locked (verified)",
                "orange" => "Unlocked",
                "yellow" => "Custom key",
                "red" => "Compromised",
                _ => null
            }
        };

        var encryption = Prop("ro.crypto.state") switch
        {
            "encrypted" => $"Encrypted ({Prop("ro.crypto.type") ?? "on"})",
            "unencrypted" => "Not encrypted",
            _ => null
        };

        var voltage = long.TryParse(BatteryField("voltage"), out var mv) && mv > 0 ? $"{mv / 1000.0:0.00} V" : null;

        var specs = new List<DeviceSpec>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                specs.Add(new DeviceSpec(label, value!.Trim()));
        }

        Add("Manufacturer", Prop("ro.product.manufacturer"));
        Add("Model", Prop("ro.product.model"));
        Add("Code name", Prop("ro.product.device"));
        Add("Android", Prop("ro.build.version.release"));
        Add("API level", Prop("ro.build.version.sdk"));
        Add("Security patch", Prop("ro.build.version.security_patch"));
        Add("Build", Prop("ro.build.display.id", "ro.build.id"));
        Add("Chipset", soc);
        Add("CPU ABI", Prop("ro.product.cpu.abi"));
        Add("CPU cores", cores?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Add("Kernel", kernel);
        Add("Baseband", Prop("gsm.version.baseband"));
        Add("Resolution", resolution);
        Add("Density", density is { } d ? $"{d} dpi" : null);
        Add("Battery voltage", voltage);
        Add("Battery type", BatteryField("technology"));
        Add("Encryption", encryption);
        Add("SELinux", selinux.Length > 0 ? selinux : null);
        Add("Secure boot", secureBoot);
        Add("Bootloader", Prop("ro.bootloader"));
        Add("Build date", Prop("ro.build.date"));
        Add("Serial", Prop("ro.serialno"));
        Add("Uptime", FormatUptime(uptime));

        return specs;
    }

    private static string? FormatUptime(double? seconds)
    {
        if (seconds is not { } s)
            return null;
        var span = TimeSpan.FromSeconds(s);
        return span.TotalDays >= 1
            ? $"{(int)span.TotalDays}d {span.Hours}h {span.Minutes}m"
            : $"{span.Hours}h {span.Minutes}m";
    }

    private async Task<int> GetSdkAsync(string serial, CancellationToken ct) =>
        int.TryParse((await _adb.ShellAsync(serial, "getprop ro.build.version.sdk", ct)).Trim(), out var sdk) ? sdk : int.MaxValue;

    private const int WifiPort = 5555;

    public async Task<string> ConnectOverWifiAsync(string serial, CancellationToken ct = default)
    {
        // Already a wireless endpoint ("ip:port") — nothing to switch.
        if (serial.Contains(':'))
            return serial;

        var ip = await GetWifiIpAsync(serial, ct)
            ?? throw new AdbException(
                "The phone has no Wi-Fi (wlan0) address. Connect it to the same Wi-Fi network as this PC, then try again.");

        await _adb.EnableTcpIpAsync(serial, WifiPort, ct);
        // adbd restarts to listen on TCP; it refuses connections for a moment while it comes back.
        await Task.Delay(1500, ct);

        return await ConnectToAddressAsync($"{ip}:{WifiPort}", ct);
    }

    public async Task<string> ConnectToAddressAsync(string address, CancellationToken ct = default)
    {
        var endpoint = WifiAddress.Normalize(address, WifiPort)
            ?? throw new ArgumentException($"\"{address}\" is not an address like 192.168.0.12 or 192.168.0.12:5555.");
        var result = await _adb.ConnectAsync(endpoint, ct);
        // adb connect exits zero even on failure, so the status text is authoritative.
        if (!WifiAddress.IsConnected(result))
            throw new AdbException($"Could not connect to {endpoint}: {result}");
        return endpoint;
    }

    public async Task<string> PairAndConnectAsync(string pairingAddress, string code, string? connectAddress, CancellationToken ct = default)
    {
        // The pairing port is the one in the phone's pairing dialog, not the one it connects on.
        var pairing = WifiAddress.Normalize(pairingAddress, defaultPort: null)
            ?? throw new ArgumentException($"\"{pairingAddress}\" is not the address and port the pairing dialog shows.");
        var digits = new string(code.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length != 6)
            throw new ArgumentException("The pairing code is the six digits the phone shows.");

        var result = await _adb.PairAsync(pairing, digits, ct);
        if (!result.Contains("Successfully paired", StringComparison.OrdinalIgnoreCase))
            throw new AdbException($"Pairing failed: {result}");

        if (!string.IsNullOrWhiteSpace(connectAddress))
            return await ConnectToAddressAsync(connectAddress, ct);

        // A paired phone announces where it accepts connections; adb may need a moment to see it.
        var host = pairing[..pairing.LastIndexOf(':')];
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (WifiAddress.FindConnectService(await _adb.MdnsServicesAsync(ct), host) is { } announced)
                return await ConnectToAddressAsync(announced, ct);
            await Task.Delay(1000, ct);
        }
        throw new AdbException(
            "Paired, but the phone did not say which port to connect on. Enter the IP address and port shown at the top of Wireless debugging.");
    }

    public Task DisconnectWifiAsync(string endpoint, CancellationToken ct = default)
        => _adb.DisconnectAsync(endpoint, ct);

    public Task StartScreenMirrorAsync(string serial, CancellationToken ct = default)
    {
        var scrcpy = ScrcpyLocator.Locate()
            ?? throw new AdbException(
                "scrcpy was not found. Click “Download scrcpy” in the Screen tab, then try again.");

        var psi = new ProcessStartInfo
        {
            FileName = scrcpy,
            UseShellExecute = false,
            // scrcpy.exe is a console app; without this it pops its own log console next to the
            // mirror. The mirror is an SDL window and is unaffected.
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "-s", serial, "--window-title", $"Iconoclast — {serial}" })
            psi.ArgumentList.Add(arg);

        // Point scrcpy at the same adb binary we use, so it talks to our running adb server
        // instead of its bundled adb starting a second server on a mismatched version.
        if (AdbLocator.Locate() is { } adb)
            psi.Environment["ADB"] = adb;

        // scrcpy owns its own SDL window and lifetime; we fire it off and don't track the process.
        Process.Start(psi);
        return Task.CompletedTask;
    }

    public Task<AppAppearance?> GetAppAppearanceAsync(string serial, string package, string? apkPath, CancellationToken ct = default)
        => _appearance.ReadAsync(serial, package, apkPath, ct);

    public async Task<AppDetails> GetAppDetailsAsync(string serial, string package, CancellationToken ct = default)
    {
        var name = Shell.Package(package);
        var details = PackageDumpParser.Parse(await _adb.ShellAsync(serial, $"dumpsys package {name}", ct));
        var memoryKb = AndroidOutputParser.ParseMemInfoTotalKb(await _adb.ShellAsync(serial, $"dumpsys meminfo {name}", ct));
        return details with { MemoryBytes = memoryKb * 1024 };
    }

    // SMS "type" column: 1 is the inbox; the rest are sent, drafts, outbox, failed and queued.
    private const string SmsInbox = "1";
    private static readonly string[] SmsProjection = ["address", "date", "type", "body"];
    private static readonly string[] ContactProjection = ["contact_id", "data1", "display_name"];

    public async Task<IReadOnlyList<SmsMessage>?> GetTextMessagesAsync(string serial, CancellationToken ct = default)
    {
        var rows = await QueryContentAsync(serial, "content://sms", SmsProjection, ct);
        return rows?
            .Where(r => !string.IsNullOrEmpty(r["address"]) && long.TryParse(r["date"], out _))
            .Select(r => new SmsMessage(
                r["address"]!,
                DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(r["date"]!)).ToLocalTime(),
                r["type"] == SmsInbox,
                r["body"] ?? ""))
            .ToList();
    }

    public async Task<IReadOnlyList<PhoneContact>?> GetContactsAsync(string serial, CancellationToken ct = default)
    {
        var rows = await QueryContentAsync(serial, "content://com.android.contacts/data/phones", ContactProjection, ct);
        return rows?
            .Where(r => !string.IsNullOrWhiteSpace(r["data1"]))
            .Select(r => new PhoneContact(r["display_name"] ?? r["data1"]!, r["data1"]!, r["contact_id"]))
            .ToList();
    }

    private const string RawContactsUri = "content://com.android.contacts/raw_contacts";

    public async Task<long> AddContactAsync(string serial, NewContact contact, CancellationToken ct = default)
    {
        // No account binds the phone's own address book; Samsung files it under "Phone", LG under its
        // own sync account. `content insert` wants at least one binding, hence starred=0. The null
        // type ("account_type:n:") would be clearer but Android 8 rejects it.
        // The new row's id is read back in the same shell call, as the largest one, and compared with
        // the largest before: `content insert` exits 0 even when it fails, and without the check the
        // name and numbers were attached to whichever contact happened to be newest. The id is printed
        // first, so a contact that fails halfway can still be found.
        const string newestId = $"content query --uri {RawContactsUri} --projection _id --sort '_id DESC' | head -n 1 | sed 's/.*_id=//'";
        var script = new StringBuilder()
            .Append($"before=$({newestId}); ")
            .Append($"content insert --uri {RawContactsUri} --bind starred:i:0; ")
            .Append($"id=$({newestId}); ")
            .Append("[ -n \"$id\" ] && [ \"$id\" != \"$before\" ] && ")
            .Append("echo RAW=$id && ")
            .Append(InsertData("vnd.android.cursor.item/name", contact.Name, extra: ""));
        foreach (var number in contact.Numbers)
            // data2=2 is Phone.TYPE_MOBILE.
            script.Append(" && ").Append(InsertData("vnd.android.cursor.item/phone_v2", number, extra: " --bind data2:i:2"));
        script.Append(" && echo DONE");

        string output;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(ContactInsertTimeout);
            try
            {
                output = await _adb.ShellAsync(serial, script.ToString(), timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new AdbException($"The phone stopped answering while adding {contact.Name}. Import again to add the rest.");
            }
        }
        var raw = ContactIdPattern.Match(output);
        if (!raw.Success)
            throw new AdbException($"The phone did not accept the contact {contact.Name}: {FirstLine(output.Trim())}");
        var id = long.Parse(raw.Groups["id"].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (!output.Contains("DONE", StringComparison.Ordinal))
        {
            await RemoveContactsAsync(serial, [id], ct);
            throw new AdbException($"The phone did not accept the contact {contact.Name}: {FirstLine(output.Trim())}");
        }
        return id;

        static string InsertData(string mimeType, string value, string extra) =>
            "content insert --uri content://com.android.contacts/data --bind raw_contact_id:i:$id "
            + $"--bind mimetype:s:{mimeType} --bind {Shell.Quote("data1:s:" + value)}{extra}";
    }

    public async Task RemoveContactsAsync(string serial, IReadOnlyList<long> rawContactIds, CancellationToken ct = default)
    {
        if (rawContactIds.Count == 0)
            return;
        // As a sync adapter the rows are deleted outright instead of being flagged for a sync that,
        // for a phone-only contact, never comes.
        var ids = string.Join(',', rawContactIds);
        await _adb.ShellAsync(serial,
            $"content delete --uri '{RawContactsUri}?caller_is_syncadapter=true' --where '_id IN ({ids})'", ct);
        var left = await _adb.ShellAsync(serial, $"content query --uri {RawContactsUri} --projection _id --where '_id IN ({ids})'", ct);
        if (left.Contains("Row:", StringComparison.Ordinal))
            throw new AdbException("Some of the added contacts could not be deleted from the phone.");
    }

    private static readonly System.Text.RegularExpressions.Regex ContactIdPattern = new(@"RAW=(?<id>\d+)");

    // One contact takes about a second even on an old phone. On an LG K10 a single insert once
    // never returned, which hung a long import halfway with no error and nothing to undo.
    private static readonly TimeSpan ContactInsertTimeout = TimeSpan.FromSeconds(30);

    private async Task<List<Dictionary<string, string?>>?> QueryContentAsync(
        string serial, string uri, IReadOnlyList<string> projection, CancellationToken ct)
    {
        var output = await _adb.ShellAsync(serial, $"content query --uri {uri} --projection {string.Join(':', projection)}", ct);
        return AndroidOutputParser.IsContentAccessDenied(output) ? null : AndroidOutputParser.ParseContentRows(output, projection);
    }

    public async Task<SecuritySnapshot> GetSecuritySnapshotAsync(string serial, CancellationToken ct = default)
    {
        Task<string> Shell(string command) => _adb.ShellAsync(serial, command, ct);

        var props = AndroidOutputParser.ParseKeyValueLines(await Shell(
            "echo patch=$(getprop ro.build.version.security_patch); echo crypto=$(getprop ro.crypto.state); " +
            "echo debuggable=$(getprop ro.debuggable); echo verifier=$(settings get global package_verifier_enable); " +
            "echo sms=$(settings get secure sms_default_application)"));
        // Any su on the usual paths counts; an app reaching it is all rooting takes.
        var su = await Shell("ls /system/xbin/su /system/bin/su /sbin/su /su/bin/su 2>/dev/null");

        return new SecuritySnapshot
        {
            SecurityPatch = NullIfEmpty(props.GetValueOrDefault("patch")),
            Encrypted = props.GetValueOrDefault("crypto") switch
            {
                "encrypted" => true,
                "unencrypted" => false,
                _ => null
            },
            Rooted = su.Trim().Length > 0 || props.GetValueOrDefault("debuggable") == "1",
            // Unset means the default, which is on.
            AppVerificationOn = props.GetValueOrDefault("verifier") switch
            {
                "0" => false,
                "1" => true,
                _ => null
            },
            DefaultSmsApp = NullIfEmpty(props.GetValueOrDefault("sms")),
            AccessibilityServices = AndroidOutputParser.ParseComponentList(
                await Shell("settings get secure enabled_accessibility_services")),
            NotificationListeners = AndroidOutputParser.ParseComponentList(
                await Shell("settings get secure enabled_notification_listeners")),
            DeviceAdmins = AndroidOutputParser.ParseDeviceAdmins(await Shell("dumpsys device_policy")),
            LauncherPackages = AndroidOutputParser.ParseLauncherPackages(await Shell(
                "cmd package query-activities --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER 2>&1")),
            Packages = PackageDumpParser.ParseAll(await DumpPackagesAsync(serial, ct))
        };

        static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) || value == "null" ? null : value.Trim();
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<AppPermission>>> GetAllPermissionsAsync(string serial, CancellationToken ct = default)
    {
        var all = PackageDumpParser.ParseAll(await DumpPackagesAsync(serial, ct));
        return all.ToDictionary(p => p.Key, p => p.Value.Permissions, StringComparer.Ordinal);
    }

    public async Task<string?> GetHardwareSerialAsync(string serial, CancellationToken ct = default)
    {
        var value = (await _adb.ShellAsync(serial, "getprop ro.serialno", ct)).Trim();
        // Some emulators and custom builds leave it empty or set it to "unknown".
        return value.Length == 0 || value.Equals("unknown", StringComparison.OrdinalIgnoreCase) ? null : value;
    }

    public async Task<string?> GetInstallerAsync(string serial, string packageName, CancellationToken ct = default)
    {
        var package = Shell.Package(packageName);
        var output = await _adb.ShellAsync(serial, $"pm list packages -i {package}", ct);
        return AndroidOutputParser.ParseInstaller(output, package);
    }

    public async Task<IReadOnlyList<string>> BackupApkAsync(string serial, string package, string localDirectory, CancellationToken ct = default)
    {
        var remotePaths = AndroidOutputParser.ParsePmPath(
            await _adb.ShellAsync(serial, $"pm path {Shell.Package(package)}", ct));
        if (remotePaths.Count == 0)
            return [];

        // One folder per app keeps a split set together, which is how it must be reinstalled
        // (adb install-multiple). The package name was validated above, so it is safe as a folder.
        var target = Directory.CreateDirectory(Path.Combine(localDirectory, package)).FullName;
        var written = new List<string>();
        foreach (var remote in remotePaths)
        {
            var local = Path.Combine(target, SafeLocalName(remote));
            await _adb.PullAsync(serial, remote, local, ct);
            written.Add(local);
        }
        return written;
    }

    // The remote file name comes from the device, so it must not be able to step outside the
    // backup folder or carry characters Windows rejects.
    private static string SafeLocalName(string remotePath)
    {
        var name = remotePath[(remotePath.LastIndexOf('/') + 1)..];
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return cleaned.Length == 0 ? "base.apk" : cleaned;
    }

    private async Task<string?> GetWifiIpAsync(string serial, CancellationToken ct)
    {
        var ip = AndroidOutputParser.ParseWlanIp(await _adb.ShellAsync(serial, "ip -o -f inet addr show wlan0", ct));
        if (ip is not null)
            return ip;

        // Fallback for devices whose toybox lacks `ip -o`.
        return AndroidOutputParser.ParseWlanIp(await _adb.ShellAsync(serial, "ifconfig wlan0", ct));
    }

    public async Task<IReadOnlyList<RemoteFile>> ListDirectoryAsync(string serial, string path, CancellationToken ct = default)
    {
        var normalized = string.IsNullOrWhiteSpace(path) ? "/" : path;
        var output = await _adb.ShellAsync(serial, $"ls -1Ap {Shell.Quote(normalized)}", ct);
        var basePath = normalized == "/" ? string.Empty : normalized.TrimEnd('/');

        // Android 4's ls knows neither -1 nor -p. The slash makes it list /sdcard, a link, not name it.
        var entries = output.StartsWith("ls: Unknown option", StringComparison.Ordinal)
            ? AndroidOutputParser.ParseToolboxNames(await _adb.ShellAsync(serial, $"ls -l -a {Shell.Quote(basePath + "/")}", ct))
            : AndroidOutputParser.ParseLsNames(output);

        return entries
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
