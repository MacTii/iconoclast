using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Diagnostics;

// One app's share of RAM, its processes added up. State is that of its most protected process.
public sealed record MemoryRow(string Name, string? PackageName, long Bytes, ProcessState State, int Processes)
{
    public bool IsUserApp { get; init; }

    // Only an app running in the background on its own gives memory back when stopped. Cached apps
    // are already free for the taking, stopping a visible app breaks what is on screen, and a system
    // app working in the background may be the keyboard or the SMS app.
    public bool CanStop => IsUserApp && State is ProcessState.Service or ProcessState.Perceptible;
}

public sealed record MemoryUseReport(long TotalBytes, long FreeBytes, long CachedBytes, IReadOnlyList<MemoryRow> Rows)
{
    public long UsedBytes => TotalBytes - FreeBytes;
}

public static class MemoryAnalyzer
{
    public const int MaxRows = 15;

    public static MemoryUseReport Analyze(MemoryUse use, IEnumerable<InstalledApp> apps)
    {
        var installed = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);
        var rows = use.Processes
            .Where(p => p.State != ProcessState.Native)
            .GroupBy(p => Owner(p.Name, installed), StringComparer.Ordinal)
            .Select(g =>
            {
                var app = installed.GetValueOrDefault(g.Key);
                var name = app?.Label ?? (g.Key == "system" ? "Android system" : g.Key);
                return new MemoryRow(name, app?.PackageName, g.Sum(p => p.Bytes), g.Min(p => p.State), g.Count())
                {
                    IsUserApp = app?.Type == AppType.User
                };
            })
            .OrderByDescending(r => r.Bytes)
            .Take(MaxRows)
            .ToList();
        return new MemoryUseReport(use.TotalBytes, use.FreeBytes, use.CachedBytes, rows);
    }

    // "com.app:sync" is a second process of com.app, and so is "com.google.android.gms.unstable"
    // of com.google.android.gms: the longest installed package the name starts with owns it. Two-part
    // names stay out, since LG ships a package called just "com.lge".
    private static string Owner(string process, IReadOnlyDictionary<string, InstalledApp> installed)
    {
        var name = process.Split(':')[0];
        for (var candidate = name; candidate.Count(c => c == '.') >= 2; candidate = candidate[..candidate.LastIndexOf('.')])
            if (installed.ContainsKey(candidate))
                return candidate;
        return name;
    }
}
