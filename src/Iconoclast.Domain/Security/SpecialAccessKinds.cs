namespace Iconoclast.Domain.Security;

public static class SpecialAccessKinds
{
    // The app op Android checks for each kind, and the permission an app must request to be
    // given it. Kinds missing here are enabled services, not app ops.
    public static readonly IReadOnlyDictionary<SpecialAccessKind, (string AppOp, string Permission)> AppOps =
        new Dictionary<SpecialAccessKind, (string, string)>
        {
            [SpecialAccessKind.DisplayOverApps] = ("SYSTEM_ALERT_WINDOW", "android.permission.SYSTEM_ALERT_WINDOW"),
            [SpecialAccessKind.InstallApps] = ("REQUEST_INSTALL_PACKAGES", "android.permission.REQUEST_INSTALL_PACKAGES"),
            [SpecialAccessKind.UsageAccess] = ("GET_USAGE_STATS", "android.permission.PACKAGE_USAGE_STATS"),
            [SpecialAccessKind.ModifySettings] = ("WRITE_SETTINGS", "android.permission.WRITE_SETTINGS"),
            [SpecialAccessKind.AllFilesAccess] = ("MANAGE_EXTERNAL_STORAGE", "android.permission.MANAGE_EXTERNAL_STORAGE")
        };

    public static bool CanSwitchOff(SpecialAccessKind kind) => AppOps.ContainsKey(kind);

    public static string Title(SpecialAccessKind kind) => kind switch
    {
        SpecialAccessKind.Accessibility => "Accessibility",
        SpecialAccessKind.NotificationAccess => "Notification access",
        SpecialAccessKind.DeviceAdmin => "Device admin",
        SpecialAccessKind.DisplayOverApps => "Display over other apps",
        SpecialAccessKind.InstallApps => "Install unknown apps",
        SpecialAccessKind.UsageAccess => "Usage access",
        SpecialAccessKind.ModifySettings => "Modify system settings",
        SpecialAccessKind.AllFilesAccess => "All files access",
        _ => kind.ToString()
    };

    public static string Explanation(SpecialAccessKind kind) => kind switch
    {
        SpecialAccessKind.Accessibility =>
            "Reads everything on screen, passwords included, and can tap for you. Banking trojans depend on it.",
        SpecialAccessKind.NotificationAccess =>
            "Sees every notification: message previews and one-time login codes.",
        SpecialAccessKind.DeviceAdmin =>
            "Can lock or wipe the phone, and cannot be uninstalled while it is active.",
        SpecialAccessKind.DisplayOverApps =>
            "Draws on top of other apps: chat bubbles, but also fake login screens over a banking app.",
        SpecialAccessKind.InstallApps =>
            "Can install other apps, from outside any store.",
        SpecialAccessKind.UsageAccess =>
            "Knows which apps you use, when and for how long.",
        SpecialAccessKind.ModifySettings =>
            "Changes system settings such as brightness, ringtone and screen timeout.",
        SpecialAccessKind.AllFilesAccess =>
            "Reads and changes every file in shared storage, not just its own and your media.",
        _ => string.Empty
    };

    // Where to switch off the kinds Iconoclast cannot: an intent action for `am start`.
    public static string? SettingsAction(SpecialAccessKind kind) => kind switch
    {
        SpecialAccessKind.Accessibility => "android.settings.ACCESSIBILITY_SETTINGS",
        SpecialAccessKind.NotificationAccess => "android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS",
        SpecialAccessKind.DeviceAdmin => "android.settings.SECURITY_SETTINGS",
        _ => null
    };
}
