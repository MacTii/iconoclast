namespace Iconoclast.Domain.Applications;

public enum AppState
{
    Enabled,
    Disabled,
    UninstalledForUser,
    Unknown,

    // Android knows the package but its APK is gone: moved to an SD card that is no longer
    // inserted, or removed with its data kept (pm uninstall -k). Restore cannot bring it back
    // without the APK. Appended last: states are stored as integers.
    ApkMissing,

    // Disabled until used: Samsung's auto-disabler (and others) put unused apps in this state, and
    // Android enables the app again by itself the moment the user opens it.
    Sleeping
}
