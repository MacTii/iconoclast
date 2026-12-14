namespace Iconoclast.Domain.Changes;

// Stored in the change log as its integer value: append new actions, never reorder.
public enum ChangeAction
{
    UninstallForUser,
    Reinstall,
    Disable,
    Enable,
    RevokePermission,
    GrantPermission
}
