using Iconoclast.Application.Network;
using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Backup;
using Iconoclast.Application.Diagnostics;
using Iconoclast.Application.Battery;
using Iconoclast.Application.Messaging;
using Iconoclast.Application.Security;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;

namespace Iconoclast.Application.Services;

// The UI's point of contact with the device. Every modification goes through here so it
// lands in the change log and can be undone — the UI never calls IDeviceService directly.
public sealed class DeviceManager
{
    private readonly IDeviceService _device;
    private readonly IChangeLog _log;
    private readonly IPackageCatalog _catalog;
    private readonly IApkInspector _apks;
    private readonly string _removedAppsFolder;
    private readonly string _deletedFilesFolder;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _phoneIds = new(StringComparer.Ordinal);

    // removedAppsFolder keeps the APKs of user apps removed from phones, so the removal can be undone.
    public DeviceManager(IDeviceService device, IChangeLog log, IPackageCatalog catalog, IApkInspector apks,
        string? removedAppsFolder = null, string? deletedFilesFolder = null)
    {
        _deletedFilesFolder = deletedFilesFolder ?? Path.Combine(Path.GetTempPath(), "Iconoclast", "deleted-files");
        _device = device;
        _log = log;
        _catalog = catalog;
        _apks = apks;
        _removedAppsFolder = removedAppsFolder ?? Path.Combine(Path.GetTempPath(), "Iconoclast", "removed-apps");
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

    public Task<string> ConnectToAddressAsync(string address, CancellationToken ct = default)
        => _device.ConnectToAddressAsync(address, ct);

    public Task<string> PairAndConnectAsync(string pairingAddress, string code, string? connectAddress, CancellationToken ct = default)
        => _device.PairAndConnectAsync(pairingAddress, code, connectAddress, ct);

    public Task DisconnectWifiAsync(string endpoint, CancellationToken ct = default)
        => _device.DisconnectWifiAsync(endpoint, ct);

    public Task StartScreenMirrorAsync(string serial, CancellationToken ct = default)
        => _device.StartScreenMirrorAsync(serial, ct);

    // Read-only: not written to the change log.
    public Task<AppAppearance?> GetAppAppearanceAsync(string serial, string package, string? apkPath, CancellationToken ct = default)
        => _device.GetAppAppearanceAsync(serial, package, apkPath, ct);

    public Task<AppDetails> GetAppDetailsAsync(string serial, string package, CancellationToken ct = default)
        => _device.GetAppDetailsAsync(serial, package, ct);

    // Read-only, like everything else in the security review: it suggests, the user decides.
    public async Task<IReadOnlyList<SecurityFinding>> ScanSecurityAsync(
        string serial, IEnumerable<InstalledApp> apps, CancellationToken ct = default)
    {
        var snapshot = await _device.GetSecuritySnapshotAsync(serial, ct);
        return SecurityAnalyzer.Analyze(snapshot, apps, DateOnly.FromDateTime(DateTime.Now));
    }

    // Read-only and local: texts and contacts are analysed on this computer and never stored.
    public async Task<MessagesReport> ScanMessagesAsync(string serial, CancellationToken ct = default)
    {
        var texts = await _device.GetTextMessagesAsync(serial, ct);
        var contacts = await _device.GetContactsAsync(serial, ct);
        var findings = MessageAnalyzer.Analyze(texts ?? [], contacts ?? []);
        return new MessagesReport(texts?.Count, contacts?.Count, findings);
    }

    public Task<IReadOnlyList<SmsMessage>?> GetTextMessagesAsync(string serial, CancellationToken ct = default)
        => _device.GetTextMessagesAsync(serial, ct);

    public Task<IReadOnlyList<PhoneContact>?> GetContactsAsync(string serial, CancellationToken ct = default)
        => _device.GetContactsAsync(serial, ct);

    // One change-log entry for the whole batch, so a single undo takes back everything it added.
    // Contacts added before a failure still count as a (partial) success, so they can be undone.
    public async Task<ChangeRecord> AddContactsAsync(string serial, IReadOnlyList<NewContact> contacts,
        IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var added = new List<long>();
        string? error = null;
        try
        {
            foreach (var contact in contacts)
            {
                added.Add(await _device.AddContactAsync(serial, contact, ct));
                progress?.Report(added.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = ex.Message;
        }

        var record = new ChangeRecord
        {
            DeviceSerial = await PhoneIdAsync(serial, ct),
            PackageName = added.Count == 1 ? contacts[0].Name : $"{added.Count} contacts",
            Action = ChangeAction.AddContacts,
            Target = string.Join(',', added),
            PreviousState = AppState.Unknown,
            TimestampUtc = DateTimeOffset.UtcNow,
            Succeeded = added.Count > 0,
            Detail = error is null ? null : $"Added {added.Count} of {contacts.Count}: {error}"
        };
        var id = await _log.AppendAsync(record, ct);
        return record with { Id = id };
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<AppPermission>>> GetAllPermissionsAsync(string serial, CancellationToken ct = default)
        => _device.GetAllPermissionsAsync(serial, ct);

    // Copies files off the phone without changing it, so nothing goes to the change log.
    public Task<IReadOnlyList<string>> BackupApkAsync(string serial, string package, string localDirectory, CancellationToken ct = default)
        => _device.BackupApkAsync(serial, package, localDirectory, ct);

    public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>> GetRecentAccessAsync(
        string serial, CancellationToken ct = default)
        => _device.GetRecentAccessAsync(serial, ct);

    // Thirty days, like the phone's own data-usage screen; netstats keeps about three months.
    public static readonly TimeSpan DataUseWindow = TimeSpan.FromDays(30);

    public async Task<DataUseReport> GetDataUseAsync(string serial, IEnumerable<InstalledApp> apps, CancellationToken ct = default)
        => DataUsageAnalyzer.Analyze(await _device.GetDataUsageAsync(serial, DateTimeOffset.UtcNow - DataUseWindow, ct), apps);

    public Task<ChangeRecord> SetBackgroundDataAsync(string serial, InstalledApp app, bool restricted, CancellationToken ct = default)
    {
        var action = restricted ? ChangeAction.RestrictBackgroundData : ChangeAction.AllowBackgroundData;
        return ApplyAndLogAsync(serial, app.PackageName, action, target: null, app.State,
            () => ExecuteAsync(serial, app.PackageName, action, target: null, ct), ct);
    }

    public Task<IReadOnlyList<SpecialAccessGrant>> GetSpecialAccessAsync(
        string serial, IReadOnlyCollection<string> packages, CancellationToken ct = default)
        => _device.GetSpecialAccessAsync(serial, packages, ct);

    public Task<ChangeRecord> DenySpecialAccessAsync(string serial, InstalledApp app, SpecialAccessGrant grant, CancellationToken ct = default)
    {
        if (grant.AppOp is not { } op || grant.Mode is not { } mode)
            throw new InvalidOperationException($"{SpecialAccessKinds.Title(grant.Kind)} is switched off in the phone's Settings.");
        var target = $"{op}={mode}{(grant.IsUidMode ? UidSuffix : "")}";
        return ApplyAndLogAsync(serial, app.PackageName, ChangeAction.DenySpecialAccess, target, app.State,
            () => ExecuteAsync(serial, app.PackageName, ChangeAction.DenySpecialAccess, target, ct), ct);
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetBootReceiversAsync(string serial, CancellationToken ct = default)
        => _device.GetBootReceiversAsync(serial, ct);

    public Task<ChangeRecord> BlockBootStartAsync(string serial, InstalledApp app, IReadOnlyList<string> receivers, CancellationToken ct = default)
    {
        var target = string.Join(',', receivers);
        return ApplyAndLogAsync(serial, app.PackageName, ChangeAction.BlockBootStart, target, app.State,
            () => ExecuteAsync(serial, app.PackageName, ChangeAction.BlockBootStart, target, ct), ct);
    }

    public Task OpenSettingsAsync(string serial, string intentAction, CancellationToken ct = default)
        => _device.OpenSettingsAsync(serial, intentAction, ct);

    public Task OpenAppSettingsAsync(string serial, string packageName, CancellationToken ct = default)
        => _device.OpenAppSettingsAsync(serial, packageName, ct);

    private const string UidSuffix = ";uid";

    // The op is denied with "ignore", which every Android version accepts ("deny" came later).
    private Task SetSpecialAccessAsync(string serial, string packageName, string target, bool restore, CancellationToken ct)
    {
        var forUid = target.EndsWith(UidSuffix, StringComparison.Ordinal);
        var (op, mode) = target[..^(forUid ? UidSuffix.Length : 0)].Split('=', 2) switch
        {
            [var o, var m] => (o, m),
            _ => throw new InvalidOperationException($"This change log entry does not say which access it changed: \"{target}\".")
        };
        return _device.SetAppOpAsync(serial, packageName, op, restore ? mode : "ignore", forUid, ct);
    }

    public Task<BackupResult> BackupAsync(string serial, string deviceName, IReadOnlyList<InstalledApp> apps, string root,
        BackupOptions options, IProgress<BackupProgress>? progress = null, CancellationToken ct = default)
        => new PhoneBackup(_device).RunAsync(serial, deviceName, apps, root, options, progress, ct);

    // Null when every photo was already on the phone. Photos copied before a failure or a stop still
    // count, so they can be undone.
    public async Task<(PhotoRestoreResult Result, ChangeRecord? Record)> RestorePhotosAsync(string serial, string backupFolder,
        IProgress<BackupProgress>? progress = null, CancellationToken ct = default)
    {
        var result = await new PhotoRestore(_device).RunAsync(serial, backupFolder, progress, ct);
        if (result.Added.Count == 0)
            return (result, null);

        var record = new ChangeRecord
        {
            DeviceSerial = await PhoneIdAsync(serial, CancellationToken.None),
            PackageName = result.Added.Count == 1 ? Path.GetFileName(result.Added[0].Remote) : $"{result.Added.Count} photos",
            Action = ChangeAction.AddPhotos,
            Target = System.Text.Json.JsonSerializer.Serialize(result.Added),
            PreviousState = AppState.Unknown,
            TimestampUtc = DateTimeOffset.UtcNow,
            Succeeded = true,
            Detail = result.Added.Count == result.Planned ? null
                : $"Copied {result.Added.Count} of {result.Planned}: {result.Error ?? "stopped"}"
        };
        var id = await _log.AppendAsync(record, CancellationToken.None);
        return (result, record with { Id = id });
    }

    private async Task RemovePhotosAsync(string serial, string target, CancellationToken ct)
    {
        var photos = System.Text.Json.JsonSerializer.Deserialize<List<RestoredPhoto>>(target) ?? [];
        // The backup may have been deleted since, which makes the phone's copy the only one left.
        var orphaned = photos.Count(p => !File.Exists(p.Local) || new FileInfo(p.Local).Length != p.Bytes);
        if (orphaned > 0)
            throw new IOException($"{orphaned} of these photos are no longer in the backup on this PC, so nothing was deleted from the phone.");

        var onPhone = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var folder in photos.Select(p => p.Remote[..p.Remote.LastIndexOf('/')]).Distinct())
            foreach (var file in await _device.ListFolderFilesAsync(serial, folder, ct))
                onPhone[file.Path] = file.Bytes;

        // A photo edited on the phone since has another size and stays.
        foreach (var photo in photos.Where(p => onPhone.TryGetValue(p.Remote, out var size) && size == p.Bytes))
            await _device.DeleteAsync(serial, photo.Remote, isDirectory: false, ct);
    }

    public async Task<BatteryUseReport> GetBatteryUseAsync(
        string serial, IEnumerable<InstalledApp> apps, CancellationToken ct = default)
        => BatteryAnalyzer.Analyze(await _device.GetBatteryUsageAsync(serial, ct), apps);

    public async Task<IReadOnlyList<UnusedApp>> GetUnusedAppsAsync(
        string serial, IEnumerable<InstalledApp> apps, CancellationToken ct = default)
        => UnusedAppsAnalyzer.Find(await _device.GetAppActivityAsync(serial, ct), apps, DateTime.Now);

    public async Task<MemoryUseReport> GetMemoryUseAsync(string serial, IEnumerable<InstalledApp> apps, CancellationToken ct = default)
        => MemoryAnalyzer.Analyze(await _device.GetMemoryUseAsync(serial, ct), apps);

    public Task<CleanupReport> GetCleanupReportAsync(string serial, CancellationToken ct = default)
        => _device.GetCleanupReportAsync(serial, ct);

    public Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
        => _device.PullAsync(serial, remotePath, localPath, ct);

    public Task PushAsync(string serial, string localPath, string remoteDirectory, CancellationToken ct = default)
        => _device.PushAsync(serial, localPath, remoteDirectory, ct);

    public Task PullFilesAsync(string serial, IReadOnlyList<string> remotePaths, string localDirectory, CancellationToken ct = default)
        => _device.PullFilesAsync(serial, remotePaths, localDirectory, ct);

    public Task<IReadOnlyList<RemoteFileStat>> ListFolderFilesAsync(string serial, string directory, CancellationToken ct = default)
        => _device.ListFolderFilesAsync(serial, directory, ct);

    public Task<IReadOnlyList<RemoteFileStat>> ListFilesAsync(string serial, string directory, CancellationToken ct = default)
        => _device.ListFilesAsync(serial, directory, ct);

    // Each file is copied to the PC before anything is deleted, and nothing is deleted unless every
    // copy arrived whole, so undo can always put the files back. The copies stay in the change
    // log's folder until the user removes them.
    public async Task<ChangeRecord> DeleteFilesAsync(string serial, IReadOnlyList<RemoteFileStat> files, CancellationToken ct = default)
    {
        var folder = Path.Combine(_deletedFilesFolder, SafeFolderName(await PhoneIdAsync(serial, ct)), $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}");
        var deleted = 0;
        string? error = null;
        try
        {
            var manifest = new List<DeletedFile>();
            for (var i = 0; i < files.Count; i++)
            {
                // One subfolder per file keeps its original name, which is what the restore pushes.
                var local = Path.Combine(folder, i.ToString(System.Globalization.CultureInfo.InvariantCulture), Path.GetFileName(files[i].Path));
                Directory.CreateDirectory(Path.GetDirectoryName(local)!);
                await _device.PullAsync(serial, files[i].Path, local, ct);
                if (!File.Exists(local) || new FileInfo(local).Length != files[i].Bytes)
                    throw new IOException($"Could not keep a copy of {Path.GetFileName(files[i].Path)} on this PC, so nothing was deleted.");
                manifest.Add(new DeletedFile(files[i].Path, Path.GetRelativePath(folder, local), files[i].Modified.ToUnixTimeSeconds()));
            }
            await File.WriteAllTextAsync(Path.Combine(folder, ManifestName), System.Text.Json.JsonSerializer.Serialize(manifest), ct);

            foreach (var file in files)
            {
                await _device.DeleteAsync(serial, file.Path, isDirectory: false, ct);
                deleted++;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = ex.Message;
        }

        // A batch that stops partway still counts as done for the files already gone, so they
        // can be undone; restoring one that was never deleted only rewrites the same bytes.
        var record = new ChangeRecord
        {
            DeviceSerial = await PhoneIdAsync(serial, ct),
            PackageName = files.Count == 1 ? Path.GetFileName(files[0].Path) : $"{files.Count} files",
            Action = ChangeAction.DeleteFiles,
            Target = folder,
            PreviousState = AppState.Unknown,
            TimestampUtc = DateTimeOffset.UtcNow,
            Succeeded = deleted > 0,
            Detail = error is null ? null : $"Deleted {deleted} of {files.Count}: {error}"
        };
        var id = await _log.AppendAsync(record, ct);
        return record with { Id = id };
    }

    private const string ManifestName = "files.json";

    private sealed record DeletedFile(string Remote, string Local, long Modified);

    private async Task RestoreFilesAsync(string serial, string folder, CancellationToken ct)
    {
        var manifest = System.Text.Json.JsonSerializer.Deserialize<List<DeletedFile>>(
            await File.ReadAllTextAsync(Path.Combine(folder, ManifestName), ct)) ?? [];
        foreach (var file in manifest)
        {
            var directory = file.Remote[..file.Remote.LastIndexOf('/')];
            await _device.PushAsync(serial, Path.Combine(folder, file.Local), directory, ct);
            await _device.RestoreFileDetailsAsync(serial, file.Remote, DateTimeOffset.FromUnixTimeSeconds(file.Modified), ct);
        }
    }

    // File deletion is irreversible, so it is not part of the reversible change log — the UI
    // confirms before calling this.
    public Task DeleteFileAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default)
        => _device.DeleteAsync(serial, remotePath, isDirectory, ct);

    // Not logged: a stopped app restarts on its own next time it is used, so there is no
    // lasting change to undo.
    public Task ForceStopAsync(string serial, string packageName, CancellationToken ct = default)
        => _device.ForceStopAsync(serial, packageName, ct);

    public Task TrimCachesAsync(string serial, CancellationToken ct = default)
        => _device.TrimCachesAsync(serial, ct);

    public async Task<ChangeRecord> ApplyAsync(string serial, InstalledApp app, ChangeAction action, CancellationToken ct = default)
    {
        if (action == ChangeAction.UninstallForUser && app.Type == AppType.User)
            return await RemoveUserAppAsync(serial, app, ct);

        // A user app removed earlier comes back from the copy kept then, if there is one.
        var target = action == ChangeAction.Reinstall ? LatestRemovedCopy(await PhoneIdAsync(serial, ct), app.PackageName) : null;
        return await ApplyAndLogAsync(serial, app.PackageName, action, target, app.State,
            () => ExecuteAsync(serial, app.PackageName, action, target, ct), ct);
    }

    // Removing a system app for the user leaves its APK on the system partition, so it can always be
    // reinstalled. A user app has no such copy: when its only user removes it, Android deletes the APK
    // (seen on Android 8.1), and only Google Play could bring it back. So its APK is copied to the PC
    // first, and the removal is refused when that copy cannot be made.
    private async Task<ChangeRecord> RemoveUserAppAsync(string serial, InstalledApp app, CancellationToken ct)
    {
        var folder = Path.Combine(_removedAppsFolder, SafeFolderName(await PhoneIdAsync(serial, ct)), $"{DateTime.UtcNow:yyyyMMdd-HHmmss}");
        return await ApplyAndLogAsync(serial, app.PackageName, ChangeAction.UninstallForUser, Path.Combine(folder, app.PackageName),
            app.State, async () =>
            {
                IReadOnlyList<string> copied;
                try
                {
                    copied = await _device.BackupApkAsync(serial, app.PackageName, folder, ct);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"Could not keep a copy of the app to undo with, so it was not removed: {ex.Message}");
                }
                if (copied.Count == 0)
                    throw new InvalidOperationException("Could not keep a copy of the app to undo with, so it was not removed.");

                if (await _device.GetInstallerAsync(serial, app.PackageName, ct) is { } installer)
                    await File.WriteAllTextAsync(Path.Combine(folder, app.PackageName, InstallerFile), installer, ct);

                await _device.UninstallForUserAsync(serial, app.PackageName, ct);
            }, ct);
    }

    private string? LatestRemovedCopy(string phoneId, string packageName)
    {
        var root = Path.Combine(_removedAppsFolder, SafeFolderName(phoneId));
        if (!Directory.Exists(root))
            return null;
        // Folder names are timestamps, so the last one in order is the newest copy.
        return Directory.GetDirectories(root)
            .OrderBy(d => d, StringComparer.Ordinal)
            .Select(d => Path.Combine(d, packageName))
            .LastOrDefault(HasApks);
    }

    // Reinstalling from the PC would otherwise make adb the app's installer, and Google Play
    // only keeps updating the apps it installed itself.
    private const string InstallerFile = "installer.txt";

    private static string? KeptInstaller(string folder)
    {
        var path = Path.Combine(folder, InstallerFile);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    private static bool HasApks(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.apk").Any();

    // Serials over Wi-Fi are "192.168.1.20:5555"; a colon is not allowed in a Windows folder name.
    private static string SafeFolderName(string serial) =>
        string.Concat(serial.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ':' ? '_' : c));

    public Task<ChangeRecord> SetPermissionAsync(string serial, InstalledApp app, string permission, bool granted, CancellationToken ct = default)
    {
        var action = granted ? ChangeAction.GrantPermission : ChangeAction.RevokePermission;
        return ApplyAndLogAsync(serial, app.PackageName, action, permission, app.State,
            () => ExecuteAsync(serial, app.PackageName, action, permission, ct), ct);
    }

    public ApkInfo? InspectApk(string localPath) => _apks.Inspect(localPath);

    // `existing` is the app as the phone has it now, or null when the package is new to it: that
    // decides whether the change can be undone (see ChangeAction.Install and Update).
    public Task<ChangeRecord> InstallAsync(
        string serial, ApkInfo apk, IReadOnlyList<string> localApks, InstalledApp? existing, CancellationToken ct = default)
    {
        var action = existing is null ? ChangeAction.Install : ChangeAction.Update;
        var target = apk.VersionName is { } version ? $"version {version}" : null;
        return ApplyAndLogAsync(serial, apk.PackageName, action, target, existing?.State ?? AppState.Unknown,
            () => _device.InstallAsync(serial, localApks, ct: ct), ct);
    }

    private async Task<ChangeRecord> ApplyAndLogAsync(
        string serial, string packageName, ChangeAction action, string? target, AppState previousState,
        Func<Task> execute, CancellationToken ct)
    {
        bool succeeded = true;
        string? detail = null;

        try
        {
            await execute();
        }
        // The phone refused before changing anything: nothing happened, so nothing is logged.
        catch (NotSupportedException)
        {
            throw;
        }
        catch (Exception ex)
        {
            succeeded = false;
            detail = ex.Message;
        }

        var record = new ChangeRecord
        {
            DeviceSerial = await PhoneIdAsync(serial, ct),
            PackageName = packageName,
            Action = action,
            Target = target,
            PreviousState = previousState,
            TimestampUtc = DateTimeOffset.UtcNow,
            Succeeded = succeeded,
            Detail = detail
        };

        var id = await _log.AppendAsync(record, ct);
        return record with { Id = id };
    }

    // `serial` is the connection the phone is on now, which may differ from the one the change
    // was made over (USB then, Wi-Fi now): the record only names the phone.
    public async Task UndoAsync(string serial, ChangeRecord record, CancellationToken ct = default)
    {
        if (record.Reverted)
            return;

        await ExecuteAsync(serial, record.PackageName, Inverse(record.Action), record.Target, ct);
        await _log.MarkRevertedAsync(record.Id, ct);
    }

    // Entries written before history was kept per phone carry the connection's serial instead, so
    // both are read.
    public async Task<IReadOnlyList<ChangeRecord>> GetHistoryAsync(string serial, CancellationToken ct = default)
    {
        var phoneId = await PhoneIdAsync(serial, ct);
        var records = await _log.GetForDeviceAsync(phoneId, ct);
        if (phoneId == serial)
            return records;
        return [.. records.Concat(await _log.GetForDeviceAsync(serial, ct)).OrderByDescending(r => r.Id)];
    }

    // A phone gets a different adb serial over Wi-Fi ("192.168.0.5:5555") than over USB, so the
    // change log is keyed by the phone's own serial number to keep one history per phone.
    private async Task<string> PhoneIdAsync(string serial, CancellationToken ct)
    {
        if (_phoneIds.TryGetValue(serial, out var known))
            return known;
        try
        {
            var id = await _device.GetHardwareSerialAsync(serial, ct) ?? serial;
            _phoneIds[serial] = id;
            return id;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A change that already happened must still be logged, even if the phone just dropped off.
            return serial;
        }
    }

    private Task ExecuteAsync(string serial, string packageName, ChangeAction action, string? target, CancellationToken ct) => action switch
    {
        ChangeAction.UninstallForUser => _device.UninstallForUserAsync(serial, packageName, ct),
        // The target, when set, is the copy of a removed user app's APKs kept on the PC.
        ChangeAction.Reinstall when target is not null && HasApks(target) =>
            _device.InstallAsync(serial, Directory.GetFiles(target, "*.apk"), KeptInstaller(target), ct),
        ChangeAction.Reinstall => _device.ReinstallAsync(serial, packageName, ct),
        ChangeAction.Disable => _device.DisableAsync(serial, packageName, ct),
        ChangeAction.Enable => _device.EnableAsync(serial, packageName, ct),
        ChangeAction.RevokePermission => _device.SetPermissionAsync(serial, packageName, RequireTarget(target), false, ct),
        ChangeAction.GrantPermission => _device.SetPermissionAsync(serial, packageName, RequireTarget(target), true, ct),
        ChangeAction.Uninstall => _device.UninstallAsync(serial, packageName, ct),
        ChangeAction.RestrictBackgroundData => _device.SetBackgroundDataRestrictedAsync(serial, packageName, true, ct),
        ChangeAction.AllowBackgroundData => _device.SetBackgroundDataRestrictedAsync(serial, packageName, false, ct),
        ChangeAction.RemoveContacts => _device.RemoveContactsAsync(serial, RawContactIds(target), ct),
        ChangeAction.RemovePhotos => RemovePhotosAsync(serial, RequireTarget(target), ct),
        ChangeAction.RestoreFiles => RestoreFilesAsync(serial, RequireTarget(target), ct),
        ChangeAction.DenySpecialAccess => SetSpecialAccessAsync(serial, packageName, RequireTarget(target), restore: false, ct),
        ChangeAction.RestoreSpecialAccess => SetSpecialAccessAsync(serial, packageName, RequireTarget(target), restore: true, ct),
        ChangeAction.BlockBootStart => _device.SetComponentsEnabledAsync(serial, Components(target), false, ct),
        ChangeAction.AllowBootStart => _device.SetComponentsEnabledAsync(serial, Components(target), true, ct),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown action.")
    };

    private static IReadOnlyList<long> RawContactIds(string? target) =>
        (target ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();

    private static IReadOnlyList<string> Components(string? target) =>
        RequireTarget(target).Split(',', StringSplitOptions.RemoveEmptyEntries);

    private static string RequireTarget(string? target) =>
        target ?? throw new InvalidOperationException("This change log entry does not say which permission it changed.");

    private static ChangeAction Inverse(ChangeAction action) => action switch
    {
        ChangeAction.UninstallForUser => ChangeAction.Reinstall,
        ChangeAction.Reinstall => ChangeAction.UninstallForUser,
        ChangeAction.Disable => ChangeAction.Enable,
        ChangeAction.Enable => ChangeAction.Disable,
        ChangeAction.RevokePermission => ChangeAction.GrantPermission,
        ChangeAction.GrantPermission => ChangeAction.RevokePermission,
        ChangeAction.Install => ChangeAction.Uninstall,
        ChangeAction.RestrictBackgroundData => ChangeAction.AllowBackgroundData,
        ChangeAction.AllowBackgroundData => ChangeAction.RestrictBackgroundData,
        ChangeAction.AddContacts => ChangeAction.RemoveContacts,
        ChangeAction.DeleteFiles => ChangeAction.RestoreFiles,
        ChangeAction.AddPhotos => ChangeAction.RemovePhotos,
        ChangeAction.DenySpecialAccess => ChangeAction.RestoreSpecialAccess,
        ChangeAction.BlockBootStart => ChangeAction.AllowBootStart,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "This action cannot be undone.")
    };
}
