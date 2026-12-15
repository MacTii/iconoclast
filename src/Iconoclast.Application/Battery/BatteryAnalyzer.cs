using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Battery;

// One row of the battery view: an app (PackageName set) or hardware such as the screen.
public sealed record BatteryUseRow(string Name, string? PackageName, double MilliampHours, double Share, IReadOnlyList<string> Notes);

public sealed record BatteryUseReport(
    TimeSpan OnBattery, TimeSpan ScreenOffOnBattery, int? CapacityMah, double? DrainMah, IReadOnlyList<BatteryUseRow> Rows)
{
    // Below this the numbers are noise: a phone kept on a cable has seconds of data.
    public static readonly TimeSpan MeaningfulTime = TimeSpan.FromMinutes(30);
    public bool HasEnoughData => OnBattery >= MeaningfulTime;
}

public static class BatteryAnalyzer
{
    private const int MaxRows = 15;
    private const int SystemUid = 1000;

    // Lines that are bookkeeping rather than something that drew power.
    private static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase) { "Unaccounted", "Over-counted", "Overcounted" };

    public static BatteryUseReport Analyze(BatteryUsage usage, IEnumerable<InstalledApp> apps)
    {
        var installed = apps.ToDictionary(a => a.PackageName, StringComparer.Ordinal);
        var total = usage.Consumers.Where(c => !Ignored.Contains(c.Name)).Sum(c => c.MilliampHours);
        double ShareOf(double mah) => total > 0 ? mah / total : 0;

        // The same app can appear under several uids (an isolated renderer, a second user): sum them.
        var rows = usage.Consumers
            .Where(c => !Ignored.Contains(c.Name) && c.MilliampHours > 0)
            .GroupBy(c => c.Uid is { } uid ? Owner(uid, usage, installed) : (c.Name, (string?)null))
            .Select(g =>
            {
                var mah = g.Sum(c => c.MilliampHours);
                var parts = g.SelectMany(c => c.Breakdown)
                    .GroupBy(p => p.Key)
                    .ToDictionary(p => p.Key, p => p.Sum(x => x.Value));
                return new BatteryUseRow(g.Key.Item1, g.Key.Item2, mah, ShareOf(mah),
                    Notes(g.Key.Item2, mah, parts, usage, installed));
            })
            .OrderByDescending(r => r.MilliampHours)
            .Take(MaxRows)
            .ToList();

        // An exemption matters even before the app shows up in the drain, so it is always listed.
        foreach (var package in usage.UserDozeExemptions.Where(p => rows.All(r => r.PackageName != p)))
            rows.Add(new BatteryUseRow(package, package, 0, 0, [ExemptionNote]));

        return new BatteryUseReport(usage.OnBattery, usage.ScreenOffOnBattery, usage.CapacityMah, usage.ComputedDrainMah, rows);
    }

    private const string ExemptionNote = "Exempt from battery optimization: it may run freely in the background";

    private static (string, string?) Owner(int uid, BatteryUsage usage, Dictionary<string, InstalledApp> installed)
    {
        var appId = uid % 100_000;
        if (appId == SystemUid)
            return ("Android system", null);
        if (appId < 10_000)
            return ($"System service (uid {appId})", null);
        if (appId >= 99_000)
            return ("Isolated app processes", null);

        // Look the app up under user 0's uid: other users' copies are the same app.
        var packages = usage.PackagesByUid.GetValueOrDefault(uid) ?? usage.PackagesByUid.GetValueOrDefault(appId) ?? [];
        var package = packages.FirstOrDefault(installed.ContainsKey) ?? packages.FirstOrDefault();
        return package is null ? ($"Removed app (uid {appId})", null) : (package, package);
    }

    private static List<string> Notes(string? package, double mah, Dictionary<string, double> parts,
        BatteryUsage usage, Dictionary<string, InstalledApp> installed)
    {
        var notes = new List<string>();
        if (package is null)
            return notes;

        // Wake locks keep the CPU running with the screen off; a large share of an app's use
        // spent on them is the classic sign of background drain.
        if (parts.GetValueOrDefault("wake") is var wake && wake >= 1 && wake / mah >= 0.3)
            notes.Add("Keeps the phone awake in the background");
        if (parts.GetValueOrDefault("gps") is var gps && gps >= 1 && gps / mah >= 0.3)
            notes.Add("Much of it is GPS use");
        if (parts.GetValueOrDefault("radio") + parts.GetValueOrDefault("mobile_radio") is var radio && radio >= 1 && radio / mah >= 0.3)
            notes.Add("Much of it is mobile data");
        if (usage.UserDozeExemptions.Contains(package))
            notes.Add(ExemptionNote);
        return notes;
    }
}
