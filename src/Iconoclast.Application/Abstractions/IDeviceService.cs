using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Devices;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;
using Iconoclast.Domain.Messaging;
using Iconoclast.Domain.Security;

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

    // Grant or revoke one runtime permission (pm grant / pm revoke). Install-time permissions
    // cannot be changed this way; the device rejects them and this throws.
    Task SetPermissionAsync(string serial, string packageName, string permission, bool granted, CancellationToken ct = default);

    // Installs APKs from the PC: one file, or a base APK with its splits (they go in together).
    // Replaces an installed app of the same package, keeping its data. `installer` records which
    // store the phone should treat as the app's source (e.g. Google Play, which then keeps updating it).
    Task InstallAsync(string serial, IReadOnlyList<string> localApks, string? installer = null, CancellationToken ct = default);

    // The phone's own serial number, the same over USB and Wi-Fi, or null when it hides it.
    Task<string?> GetHardwareSerialAsync(string serial, CancellationToken ct = default);

    // The package of the store that installed the app, or null when it was sideloaded.
    Task<string?> GetInstallerAsync(string serial, string packageName, CancellationToken ct = default);

    // Removes the app together with its data, for every user.
    Task UninstallAsync(string serial, string packageName, CancellationToken ct = default);

    // Kill all of the app's processes (am force-stop). It starts again the next time it is
    // opened or woken, so there is nothing to undo.
    Task ForceStopAsync(string serial, string packageName, CancellationToken ct = default);

    // Safe, global cache trim (pm trim-caches) — does not delete app data.
    Task TrimCachesAsync(string serial, CancellationToken ct = default);

    Task<BatteryReport> GetBatteryAsync(string serial, CancellationToken ct = default);
    Task<StorageReport> GetStorageAsync(string serial, CancellationToken ct = default);
    Task<MemoryReport> GetMemoryAsync(string serial, CancellationToken ct = default);

    // Read-only helpers for the Files and Console tabs. These do not go through the change
    // log, so they must not be used for reversible mutations — those stay on the methods above.
    Task<IReadOnlyList<RemoteFile>> ListDirectoryAsync(string serial, string path, CancellationToken ct = default);
    Task<string> RunShellAsync(string serial, string command, CancellationToken ct = default);

    // Every file below a directory, hidden ones (.thumbnails, .trashed-…) left out.
    Task<IReadOnlyList<RemoteFileStat>> ListFilesAsync(string serial, string directory, CancellationToken ct = default);

    // The files directly in one directory, without descending; hidden ones left out.
    Task<IReadOnlyList<RemoteFileStat>> ListFolderFilesAsync(string serial, string directory, CancellationToken ct = default);

    // Gives a file put back on the phone its original date and lets the gallery index it again.
    Task RestoreFileDetailsAsync(string serial, string remotePath, DateTimeOffset modified, CancellationToken ct = default);

    // Copies files into one local folder with a single transfer.
    Task PullFilesAsync(string serial, IReadOnlyList<string> remotePaths, string localDirectory, CancellationToken ct = default);

    // Copy a file from the device to localPath on this PC.
    Task PullAsync(string serial, string remotePath, string localPath, CancellationToken ct = default);

    // Upload a local file into the given directory on the device.
    Task PushAsync(string serial, string localPath, string remoteDirectory, CancellationToken ct = default);

    // Delete a file or directory on the device. Irreversible — callers confirm first.
    Task DeleteAsync(string serial, string remotePath, bool isDirectory, CancellationToken ct = default);

    // Bytes each uid sent and received since a moment, with what is needed to name and restrict them.
    Task<DataUsage> GetDataUsageAsync(string serial, DateTimeOffset since, CancellationToken ct = default);

    // Android's per-app "Background data" switch: off keeps the app from mobile data unless it is on screen.
    Task SetBackgroundDataRestrictedAsync(string serial, string packageName, bool restricted, CancellationToken ct = default);

    // Which of `packages` hold each special access right now, as Android decides it (app-op mode,
    // falling back to the permission), not merely which ones ask for it.
    Task<IReadOnlyList<SpecialAccessGrant>> GetSpecialAccessAsync(
        string serial, IReadOnlyCollection<string> packages, CancellationToken ct = default);

    // `appops set`: `mode` is "ignore" to switch an access off, or the mode to put back.
    Task SetAppOpAsync(string serial, string packageName, string appOp, string mode, bool forUid, CancellationToken ct = default);

    // The receivers each app has enabled for the phone finishing its start-up, keyed by package.
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetBootReceiversAsync(string serial, CancellationToken ct = default);

    // `pm enable` / `pm disable` for single components ("package/.Receiver"), leaving the rest of the app alone.
    // Throws NotSupportedException, having changed nothing, where the phone allows that only to the app itself.
    Task SetComponentsEnabledAsync(string serial, IReadOnlyList<string> components, bool enabled, CancellationToken ct = default);

    // Shows a Settings page on the phone's screen; changes nothing.
    Task OpenSettingsAsync(string serial, string intentAction, CancellationToken ct = default);

    // Shows the app's own page in the phone's Settings (its battery, permissions, storage); changes nothing.
    Task OpenAppSettingsAsync(string serial, string packageName, CancellationToken ct = default);

    // How long ago each app last used each kind of sensitive data, from Android's app-op records.
    Task<IReadOnlyDictionary<string, IReadOnlyDictionary<PrivacyCategory, TimeSpan>>> GetRecentAccessAsync(
        string serial, CancellationToken ct = default);

    // Battery use per app since the last full charge, with the uid-to-package map to name them.
    Task<BatteryUsage> GetBatteryUsageAsync(string serial, CancellationToken ct = default);

    // When each app was last used, which apps can be opened and when they were installed.
    Task<AppActivity> GetAppActivityAsync(string serial, CancellationToken ct = default);

    // What each process holds in RAM right now. Slow: the phone measures every process.
    Task<MemoryUse> GetMemoryUseAsync(string serial, CancellationToken ct = default);

    // What fills shared storage and which files are likely safe to remove; reads only.
    Task<CleanupReport> GetCleanupReportAsync(string serial, CancellationToken ct = default);

    Task<IReadOnlyList<DeviceSpec>> GetSpecificationAsync(string serial, CancellationToken ct = default);

    // Capture a screenshot to localPath on this PC.
    Task CaptureScreenshotAsync(string serial, string localPath, CancellationToken ct = default);

    // Start/stop a screen recording; stop saves the resulting video to localPath on this PC.
    Task StartScreenRecordingAsync(string serial, CancellationToken ct = default);
    Task StopScreenRecordingAsync(string serial, string localPath, CancellationToken ct = default);

    // Live logcat stream; cancel the token to stop.
    IAsyncEnumerable<string> StreamLogcatAsync(string serial, CancellationToken ct = default);

    // Switch the USB-connected device's adbd to TCP and connect to it over Wi-Fi, so the cable
    // can be unplugged. Returns the "ip:port" endpoint; throws if the phone has no Wi-Fi address
    // or the connection is refused. The device keeps listening on TCP until it reboots.
    Task<string> ConnectOverWifiAsync(string serial, CancellationToken ct = default);

    // `adb connect` to an address typed by the user, a port of 5555 when none is given. Returns
    // the "ip:port" endpoint; throws when the phone does not answer.
    Task<string> ConnectToAddressAsync(string address, CancellationToken ct = default);

    // Android 11+ wireless debugging without a cable: pairs this PC using the code and port in
    // the phone's pairing dialog, then connects, on `connectAddress` or the port the phone announces.
    Task<string> PairAndConnectAsync(string pairingAddress, string code, string? connectAddress, CancellationToken ct = default);

    // Drop a Wi-Fi connection (adb disconnect ip:port). The device keeps listening.
    Task DisconnectWifiAsync(string endpoint, CancellationToken ct = default);

    // Launch a live screen mirror (scrcpy) in its own window. Throws a clear message when
    // scrcpy is not installed. Returns once the external process has been started.
    Task StartScreenMirrorAsync(string serial, CancellationToken ct = default);

    // The app's launcher name (English when the APK has it) and icon, read from its APK.
    // Returns null when the APK could not be read at all — a transient failure worth retrying —
    // as opposed to an AppAppearance whose parts are null because the app declares none.
    // apkPath is a hint that saves resolving the path again.
    Task<AppAppearance?> GetAppAppearanceAsync(string serial, string package, string? apkPath, CancellationToken ct = default);

    // Version, install dates and permissions as the package manager reports them.
    Task<AppDetails> GetAppDetailsAsync(string serial, string package, CancellationToken ct = default);

    // Everything the security review looks at, read in one pass.
    Task<SecuritySnapshot> GetSecuritySnapshotAsync(string serial, CancellationToken ct = default);

    // Null when the phone refuses ADB access to the store, as many do for SMS (an LG on Android 8.1 among them).
    Task<IReadOnlyList<SmsMessage>?> GetTextMessagesAsync(string serial, CancellationToken ct = default);
    Task<IReadOnlyList<PhoneContact>?> GetContactsAsync(string serial, CancellationToken ct = default);

    // Saves a contact in the phone's own address book (not a Google account) and returns its raw
    // contact id, which is what RemoveContactsAsync takes to delete exactly that entry again.
    Task<long> AddContactAsync(string serial, NewContact contact, CancellationToken ct = default);
    Task RemoveContactsAsync(string serial, IReadOnlyList<long> rawContactIds, CancellationToken ct = default);

    // Every app's permissions in one go, keyed by package name: the data behind the privacy review.
    Task<IReadOnlyDictionary<string, IReadOnlyList<AppPermission>>> GetAllPermissionsAsync(string serial, CancellationToken ct = default);

    // Copy the app's APK files (the base APK plus any splits) into localDirectory. Returns the
    // local paths written; empty when the app has no APK on the device.
    Task<IReadOnlyList<string>> BackupApkAsync(string serial, string package, string localDirectory, CancellationToken ct = default);
}
