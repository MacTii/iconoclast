namespace Iconoclast.Domain.Security;

// Powers Android keeps out of the usual permission prompts: each is granted on its own Settings
// page, so they are easy to forget once given.
public enum SpecialAccessKind
{
    Accessibility,
    NotificationAccess,
    DeviceAdmin,
    DisplayOverApps,
    InstallApps,
    UsageAccess,
    ModifySettings,
    AllFilesAccess
}

// One app holding one special access. The kinds held as an app op carry it, with the mode the app
// has now, so the change can be put back exactly; services the user switched on (accessibility,
// notification access, device admin) have none and are switched off in the phone's Settings.
public sealed record SpecialAccessGrant(string PackageName, SpecialAccessKind Kind)
{
    public string? AppOp { get; init; }

    // "allow", or "default" when the app holds the access through its permission alone.
    public string? Mode { get; init; }

    // Set when the mode is stored for the app's uid, which overrides the package's own mode.
    public bool IsUidMode { get; init; }

    // Null when the phone has no record of the app using it.
    public TimeSpan? LastUsed { get; init; }
}
