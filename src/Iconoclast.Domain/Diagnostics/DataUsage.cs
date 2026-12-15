namespace Iconoclast.Domain.Diagnostics;

public enum NetworkKind
{
    Wifi,
    Mobile,
    Other
}

// Bytes sent and received by one uid on one kind of network, either while it was in the foreground
// (on screen or a foreground service) or in the background.
public sealed record UidTraffic(int Uid, NetworkKind Network, bool Foreground, long Bytes);

public sealed record DataUsage(DateTimeOffset Since, IReadOnlyList<UidTraffic> Traffic)
{
    public IReadOnlyDictionary<int, IReadOnlyList<string>> PackagesByUid { get; init; } =
        new Dictionary<int, IReadOnlyList<string>>();

    // Uids the user (or Iconoclast) has cut off from mobile data in the background.
    public IReadOnlySet<int> BackgroundRestricted { get; init; } = new HashSet<int>();

    // Android's own negative uids in network statistics.
    public const int RemovedUid = -4;
    public const int TetheringUid = -5;
}
