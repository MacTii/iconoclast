using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Diagnostics;

// Turns a Linux uid from battery or network statistics into something a person recognises:
// an installed app, or a named group for system and leftover uids.
public static class UidOwners
{
    private const int SystemUid = 1000;
    private const int FirstAppUid = 10_000;
    private const int FirstIsolatedUid = 99_000;
    private const int PerUserRange = 100_000;

    // Fixed uids of Android's own daemons (AID_* in system/core's android_filesystem_config.h).
    private static readonly Dictionary<int, string> SystemServices = new()
    {
        [0] = "Kernel and root services",
        [1001] = "Phone radio service",
        [1002] = "Bluetooth service",
        [1003] = "Graphics service",
        [1010] = "Wi-Fi service",
        [1013] = "Media server",
        [1019] = "DRM service",
        [1021] = "GPS service",
        [1027] = "NFC service",
        [1036] = "System log",
        [1041] = "Audio server",
        [1046] = "Media codecs",
        [1047] = "Camera server",
        // The shell user is adb itself: this is the cost of being connected to a PC tool like this one.
        [2000] = "ADB shell (PC connection)"
    };

    public static (string Name, string? PackageName) Resolve(
        int uid, IReadOnlyDictionary<int, IReadOnlyList<string>> packagesByUid, IReadOnlySet<string> installed)
    {
        if (uid == DataUsage.TetheringUid)
            return ("Hotspot (devices using this phone's connection)", null);
        if (uid == DataUsage.RemovedUid)
            return ("Removed apps", null);

        var appId = uid % PerUserRange;
        if (appId == SystemUid)
            return ("Android system", null);
        if (appId < FirstAppUid)
            return (SystemServices.GetValueOrDefault(appId) ?? $"System service (uid {appId})", null);
        if (appId >= FirstIsolatedUid)
            return ("Isolated app processes", null);

        // Look the app up under user 0's uid: other users' copies are the same app.
        var packages = packagesByUid.GetValueOrDefault(uid) ?? packagesByUid.GetValueOrDefault(appId) ?? [];
        var package = packages.FirstOrDefault(installed.Contains) ?? packages.FirstOrDefault();
        return package is null ? ($"Removed app (uid {appId})", null) : (package, package);
    }
}
