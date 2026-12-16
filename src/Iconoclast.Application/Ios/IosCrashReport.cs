using System.Globalization;
using System.Text.RegularExpressions;
using Iconoclast.Domain.Ios;

namespace Iconoclast.Application.Ios;

public enum IosReportKind
{
    // The phone restarted on its own: a kernel panic or a reset after running out of memory.
    Restart,
    // iOS ran out of memory and closed apps to make room.
    OutOfMemory,
    AppCrash,
    // iOS caught a process using too much processor time or writing too much to storage.
    HeavyCpu,
    HeavyWrites,
    TooManyWakeups
}

public sealed record IosReportGroup(IosReportKind Kind, string Process, string? AppName, int Count, DateTime Latest);

public sealed record IosCrashSummary(int Restarts, int OutOfMemory, IReadOnlyList<IosReportGroup> Groups);

// Reads the diagnostic reports' file names ("Spotify-2026-12-14-093012.ips") — never their
// contents, which can show what an app was doing.
public static partial class IosCrashReports
{
    // Reports iOS files for its own analytics, which say nothing about the phone's health.
    private static readonly HashSet<string> Noise = new(StringComparer.Ordinal)
    {
        "WiFiLQMMetrics", "SiriSearchFeedback", "OTAUpdate", "stacks", "Assistant", "SiriAnalytics"
    };

    public static IosCrashSummary Summarize(IEnumerable<string> fileNames, IEnumerable<IosApp> apps, DateTime since)
    {
        var appsByExecutable = apps
            .Where(a => a.Executable is not null)
            .GroupBy(a => a.Executable!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);

        var reports = fileNames.Select(Parse).OfType<(IosReportKind Kind, string Process, DateTime When)>()
            .Where(r => r.When >= since)
            .ToList();

        var groups = reports
            .GroupBy(r => (r.Kind, r.Process))
            .Select(g => new IosReportGroup(g.Key.Kind, g.Key.Process,
                appsByExecutable.GetValueOrDefault(g.Key.Process), g.Count(), g.Max(r => r.When)))
            .OrderBy(g => g.Kind)
            .ThenByDescending(g => g.Count)
            .ThenByDescending(g => g.Latest)
            .ToList();

        return new IosCrashSummary(
            reports.Count(r => r.Kind == IosReportKind.Restart),
            reports.Count(r => r.Kind == IosReportKind.OutOfMemory),
            groups);
    }

    internal static (IosReportKind Kind, string Process, DateTime When)? Parse(string fileName)
    {
        var match = ReportName().Match(fileName);
        if (!match.Success
            || !DateTime.TryParseExact(match.Groups["when"].Value, "yyyy-MM-dd-HHmmss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            return null;

        var name = match.Groups["name"].Value;
        if (Noise.Contains(name))
            return null;

        return name switch
        {
            _ when name.StartsWith("panic-", StringComparison.Ordinal) || name == "SystemMemoryReset" =>
                (IosReportKind.Restart, name, when),
            "JetsamEvent" => (IosReportKind.OutOfMemory, name, when),
            _ when name.EndsWith(".cpu_resource", StringComparison.Ordinal) =>
                (IosReportKind.HeavyCpu, name[..^".cpu_resource".Length], when),
            _ when name.EndsWith(".diskwrites_resource", StringComparison.Ordinal) =>
                (IosReportKind.HeavyWrites, name[..^".diskwrites_resource".Length], when),
            _ when name.EndsWith(".wakeups_resource", StringComparison.Ordinal) =>
                (IosReportKind.TooManyWakeups, name[..^".wakeups_resource".Length], when),
            // ExcUserFault_X: iOS stopped X for misbehaving, which the user sees as a crash.
            _ when name.StartsWith("ExcUserFault_", StringComparison.Ordinal) =>
                (IosReportKind.AppCrash, name["ExcUserFault_".Length..], when),
            _ => (IosReportKind.AppCrash, name, when)
        };
    }

    // "<process>-YYYY-MM-DD-HHMMSS[.fraction].ips", with ".synced" once the phone has sent it to Apple.
    [GeneratedRegex(@"^(?<name>.+?)-(?<when>\d{4}-\d{2}-\d{2}-\d{6})(\.\d+)?\.ips(\.synced)?$")]
    private static partial Regex ReportName();
}
