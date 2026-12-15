namespace Iconoclast.Domain.Changes;

// Stored in the change log as its integer value: append new actions, never reorder.
public enum ChangeAction
{
    UninstallForUser,
    Reinstall,
    Disable,
    Enable,
    RevokePermission,
    GrantPermission,

    // An APK from the PC for a package the phone did not have; undone by uninstalling it.
    Install,

    // An APK from the PC over an app already on the phone. Not undoable: Android refuses to
    // downgrade, and the old APK is gone.
    Update,

    // A full uninstall (app and its data). Only ever run as the undo of Install.
    Uninstall,

    // Keeps the app off mobile data unless it is on screen (Android's per-app "Background data" switch).
    RestrictBackgroundData,
    AllowBackgroundData,

    // Contacts written to the phone's address book; the target lists their raw contact ids.
    AddContacts,

    // Deletes exactly the contacts an AddContacts entry added. Only ever run as its undo.
    RemoveContacts,

    // Files deleted from the phone after a copy was kept on the PC; the target is that copy's folder.
    DeleteFiles,

    // Puts the copies of a DeleteFiles entry back where they were. Only ever run as its undo.
    RestoreFiles
}

public static class ChangeActions
{
    public static bool IsReversible(this ChangeAction action) => action is
        ChangeAction.UninstallForUser or ChangeAction.Reinstall or ChangeAction.Disable or ChangeAction.Enable
        or ChangeAction.RevokePermission or ChangeAction.GrantPermission or ChangeAction.Install
        or ChangeAction.RestrictBackgroundData or ChangeAction.AllowBackgroundData or ChangeAction.AddContacts or ChangeAction.DeleteFiles;
}
