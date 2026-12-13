using Iconoclast.Domain.Applications;

namespace Iconoclast.Domain.Changes;

// Pojedynczy, odwracalny wpis dziennika. PreviousState przechowujemy po to,
// by móc odtworzyć stan sprzed zmiany nawet po restarcie aplikacji.
public sealed record ChangeRecord
{
    public long Id { get; init; }
    public required string DeviceSerial { get; init; }
    public required string PackageName { get; init; }
    public ChangeAction Action { get; init; }
    public AppState PreviousState { get; init; }
    public DateTimeOffset TimestampUtc { get; init; }
    public bool Succeeded { get; init; }
    public string? Detail { get; init; }
    public bool Reverted { get; init; }
}
