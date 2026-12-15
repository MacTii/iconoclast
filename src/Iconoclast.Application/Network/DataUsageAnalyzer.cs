using Iconoclast.Application.Diagnostics;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Network;

// One row of the data view: an app (PackageName set) or a system group.
public sealed record DataUseRow(
    string Name, string? PackageName, int? Uid, long MobileBytes, long WifiBytes, long OtherBytes,
    long BackgroundMobileBytes, bool BackgroundRestricted)
{
    public long TotalBytes => MobileBytes + WifiBytes + OtherBytes;

    // Only a real app has a uid of its own to restrict; system uids are shared by many components.
    public bool CanRestrict => PackageName is not null && Uid is not null;
}

public sealed record DataUseReport(DateTimeOffset Since, long MobileBytes, long WifiBytes, IReadOnlyList<DataUseRow> Rows);

public static class DataUsageAnalyzer
{
    private const int MaxRows = 15;

    public static DataUseReport Analyze(DataUsage usage, IEnumerable<InstalledApp> apps)
    {
        var installed = apps.Select(a => a.PackageName).ToHashSet(StringComparer.Ordinal);

        var rows = usage.Traffic
            .GroupBy(t => UidOwners.Resolve(t.Uid, usage.PackagesByUid, installed))
            .Select(g =>
            {
                long Sum(Func<UidTraffic, bool> where) => g.Where(where).Sum(t => t.Bytes);
                var package = g.Key.PackageName;
                // An app has one uid per user; the lowest is user 0's, the one Settings restricts too.
                int? uid = package is null ? null : g.Min(t => t.Uid);
                return new DataUseRow(g.Key.Name, package, uid,
                    MobileBytes: Sum(t => t.Network == NetworkKind.Mobile),
                    WifiBytes: Sum(t => t.Network == NetworkKind.Wifi),
                    OtherBytes: Sum(t => t.Network == NetworkKind.Other),
                    BackgroundMobileBytes: Sum(t => t.Network == NetworkKind.Mobile && !t.Foreground),
                    BackgroundRestricted: uid is { } u && usage.BackgroundRestricted.Contains(u));
            })
            .Where(r => r.TotalBytes > 0)
            .OrderByDescending(r => r.TotalBytes)
            .Take(MaxRows)
            .ToList();

        return new DataUseReport(usage.Since,
            usage.Traffic.Where(t => t.Network == NetworkKind.Mobile).Sum(t => t.Bytes),
            usage.Traffic.Where(t => t.Network == NetworkKind.Wifi).Sum(t => t.Bytes),
            rows);
    }
}
