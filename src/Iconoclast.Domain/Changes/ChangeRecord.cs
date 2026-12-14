using Iconoclast.Domain.Applications;

namespace Iconoclast.Domain.Changes;

// A single, reversible log entry. We keep PreviousState so the pre-change state
// can be restored even after the app restarts.
public sealed record ChangeRecord
{
    public long Id { get; init; }
    public required string DeviceSerial { get; init; }
    public required string PackageName { get; init; }
    public ChangeAction Action { get; init; }

    // What within the package the action touched, when it is not the whole app: the
    // permission name for RevokePermission/GrantPermission. Undo needs it.
    public string? Target { get; init; }
    public AppState PreviousState { get; init; }
    public DateTimeOffset TimestampUtc { get; init; }
    public bool Succeeded { get; init; }
    public string? Detail { get; init; }
    public bool Reverted { get; init; }
}
