using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Domain.Files;

namespace Iconoclast.Infrastructure.Android;

// Parses the text output of shell commands. Kept separate from the service
// because it is the most fragile part (different manufacturers, different Android
// versions) and we want to test it without a device.
internal static partial class AndroidOutputParser
{
    private static readonly char[] NewLines = ['\n', '\r'];

    public static IEnumerable<string> Lines(string output)
        => output.Split(NewLines, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static HashSet<string> ParsePackageNames(string output)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            if (!line.StartsWith("package:", StringComparison.Ordinal))
                continue;

            var value = line["package:".Length..];
            var eq = value.LastIndexOf('=');
            result.Add(eq >= 0 ? value[(eq + 1)..] : value);
        }
        return result;
    }

    // From "dumpsys diskstats": parallel JSON arrays "Package Names", "App Data Sizes" and
    // "Cache Sizes", indexed alike. Missing on devices older than Android 8 (empty result).
    public static Dictionary<string, (long Data, long Cache)> ParseDiskStats(string output)
    {
        var result = new Dictionary<string, (long, long)>(StringComparer.Ordinal);
        string[]? names = null;
        long[]? data = null, cache = null;
        foreach (var line in Lines(output))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
                continue;
            var value = line[(colon + 1)..].Trim();
            try
            {
                switch (line[..colon])
                {
                    case "Package Names": names = JsonSerializer.Deserialize<string[]>(value); break;
                    case "App Data Sizes": data = JsonSerializer.Deserialize<long[]>(value); break;
                    case "Cache Sizes": cache = JsonSerializer.Deserialize<long[]>(value); break;
                }
            }
            catch (JsonException)
            {
                // A truncated or reformatted array: leave that column unknown.
            }
        }

        if (names is null || data is null || cache is null || data.Length != names.Length || cache.Length != names.Length)
            return result;
        for (var i = 0; i < names.Length; i++)
            result[names[i]] = (data[i], cache[i]);
        return result;
    }

    // From "dumpsys meminfo <package>": the first "TOTAL" row's first number is the app's PSS in
    // KiB. Null when the app is not running ("No process found for: ...").
    public static long? ParseMemInfoTotalKb(string output)
    {
        foreach (var line in Lines(output))
        {
            if (!line.StartsWith("TOTAL", StringComparison.Ordinal))
                continue;
            var parts = line.Split([' ', ':'], StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 && long.TryParse(parts[1], out var kb) ? kb : null;
        }
        return null;
    }

    // "key=value" per line, as printed by a chain of `echo key=$(…)`. The value keeps any '='.
    public static Dictionary<string, string> ParseKeyValueLines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First()[1].Trim(), StringComparer.Ordinal);

    // `dumpsys batterystats --charged`: the "Time on battery" lines and the "Estimated power use
    // (mAh)" block, whose lines read "Uid u0a173: 1.23 ( cpu=1.1 wake=0.13 ) …" for apps and
    // "Screen: 0.09 …" for hardware. Android 10+ writes "UID" and adds fg/bg figures after the
    // total; only the total and the parenthesised parts are read.
    public static BatteryUsage ParseBatteryStats(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n');
        TimeSpan onBattery = default, screenOff = default;
        int? capacity = null;
        double? drain = null;
        var consumers = new List<PowerConsumer>();

        var inPowerBlock = false;
        var inStateBreakdown = false;
        Dictionary<string, double>? lastAppParts = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            // Android 12+ repeats the global figures per state ("(on battery, screen on)" …) under the
            // totals, and again inside each app; only the totals are read, or everything counts twice.
            if (inPowerBlock && line.StartsWith('('))
            {
                inStateBreakdown = true;
                continue;
            }
            if (line.Length == 0 || line.StartsWith("UID ", StringComparison.OrdinalIgnoreCase))
                inStateBreakdown = false;
            else if (inStateBreakdown)
                continue;

            if (line.StartsWith("Time on battery screen off:", StringComparison.Ordinal))
                screenOff = ParseDuration(line["Time on battery screen off:".Length..]);
            else if (line.StartsWith("Time on battery:", StringComparison.Ordinal))
                onBattery = ParseDuration(line["Time on battery:".Length..]);
            else if (line.StartsWith("Estimated power use", StringComparison.Ordinal))
                inPowerBlock = true;
            else if (inPowerBlock && line.Length == 0)
                inPowerBlock = false;
            else if (inPowerBlock && CapacityPattern().Match(line) is { Success: true } c)
            {
                capacity = int.TryParse(c.Groups["cap"].Value, out var cap) ? cap : null;
                drain = ParseInvariant(c.Groups["drain"].Value);
            }
            else if (inPowerBlock && PowerLinePattern().Match(line) is { Success: true } m &&
                     ParseInvariant(m.Groups["mah"].Value) is { } mah)
            {
                var name = m.Groups["name"].Value.Trim();
                int? uid = name.StartsWith("uid ", StringComparison.OrdinalIgnoreCase) ? ParseUid(name[4..].Trim()) : null;
                if (name.StartsWith("uid ", StringComparison.OrdinalIgnoreCase) && uid is null)
                    continue;

                // Android 12+ "screen: 739 apps: 739": the apps' share is already in their own lines,
                // so only the rest belongs to the hardware itself.
                if (uid is null && AppsSharePattern().Match(line) is { Success: true } share &&
                    ParseInvariant(share.Groups["apps"].Value) is { } apps)
                {
                    mah -= apps;
                    if (mah <= 0)
                        continue;
                }

                var parts = new Dictionary<string, double>(StringComparer.Ordinal);
                AddParts(parts, m.Groups["parts"].Value);
                consumers.Add(new PowerConsumer(name, uid, mah, parts));
                lastAppParts = uid is null ? null : parts;
            }
            // Android 12+ gives an app's breakdown on the line below it: "screen=423 cpu=222 cpu:fg=169 …".
            else if (inPowerBlock && lastAppParts is not null && BreakdownLinePattern().IsMatch(line))
            {
                AddParts(lastAppParts, line);
                lastAppParts = null;
            }
        }

        return new BatteryUsage
        {
            OnBattery = onBattery,
            ScreenOffOnBattery = screenOff,
            CapacityMah = capacity,
            ComputedDrainMah = drain,
            Consumers = consumers
        };
    }

    private static void AddParts(Dictionary<string, double> parts, string text)
    {
        foreach (Match part in PowerPartPattern().Matches(text))
            if (ParseInvariant(part.Groups["value"].Value) is { } value)
                parts[part.Groups["key"].Value] = value;
    }

    // "u0a173" is app 173 of user 0 (uid 10173), "u10a5" the same for user 10 and "u0i5" an
    // isolated process; system uids are printed as plain numbers.
    public static int? ParseUid(string token)
    {
        if (int.TryParse(token, out var plain))
            return plain;
        if (UidTokenPattern().Match(token) is not { Success: true } m)
            return null;
        var user = int.Parse(m.Groups["user"].Value) * 100_000;
        var id = int.Parse(m.Groups["id"].Value);
        return m.Groups["kind"].Value == "a" ? user + 10_000 + id : user + 99_000 + id;
    }

    // `pm list packages -U`: "package:com.example uid:10173".
    public static Dictionary<int, IReadOnlyList<string>> ParsePackageUids(string output)
    {
        var map = new Dictionary<int, List<string>>();
        foreach (Match m in PackageUidPattern().Matches(output))
        {
            var uid = int.Parse(m.Groups["uid"].Value);
            if (!map.TryGetValue(uid, out var list))
                map[uid] = list = [];
            list.Add(m.Groups["pkg"].Value);
        }
        return map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value);
    }

    // The same map from `dumpsys package packages`, for Android versions whose pm cannot list uids.
    public static Dictionary<int, IReadOnlyList<string>> ParsePackageDumpUids(string output) =>
        DumpedPackageUidPattern().Matches(output)
            .GroupBy(m => int.Parse(m.Groups["uid"].Value, CultureInfo.InvariantCulture), m => m.Groups["pkg"].Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Distinct().ToList());

    [GeneratedRegex(@"^  Package \[(?<pkg>[\w.]+)\][^\n]*\n\s+userId=(?<uid>\d+)", RegexOptions.Multiline)]
    private static partial Regex DumpedPackageUidPattern();

    // "Linux version 3.4.0-perf (builder@host) ...".
    public static string? ParseKernel(string procVersion) =>
        procVersion.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["Linux", "version", var release, ..] ? release : null;

    // The kernel's list of processors, "0-7" or "0-3,4-7".
    public static int? ParseCpuCount(string present)
    {
        var count = 0;
        foreach (var range in present.Trim().Split(','))
        {
            var ends = range.Split('-');
            if (!int.TryParse(ends[0], out var first) || !int.TryParse(ends[^1], out var last))
                return null;
            count += last - first + 1;
        }
        return count;
    }

    // `dumpsys deviceidle whitelist`: "system,pkg,uid" for built-in exemptions, "user,pkg,uid"
    // for apps the user exempted in Settings; only the latter are a choice worth reviewing.
    public static HashSet<string> ParseUserDozeExemptions(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split(','))
            .Where(p => p.Length >= 2 && p[0] == "user")
            .Select(p => p[1])
            .ToHashSet(StringComparer.Ordinal);

    // "1d 2h 3m 4s 540ms (0,3%) realtime": only the part before the bracket is a duration.
    private static TimeSpan ParseDuration(string text)
    {
        var total = TimeSpan.Zero;
        foreach (Match m in DurationPartPattern().Matches(text.Split('(')[0]))
        {
            var n = long.Parse(m.Groups["n"].Value);
            total += m.Groups["unit"].Value switch
            {
                "d" => TimeSpan.FromDays(n),
                "h" => TimeSpan.FromHours(n),
                "m" => TimeSpan.FromMinutes(n),
                "s" => TimeSpan.FromSeconds(n),
                _ => TimeSpan.FromMilliseconds(n)
            };
        }
        return total;
    }

    private static double? ParseInvariant(string text) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    // Android 16 puts "Rated: …, Typical: …" between the capacity and the computed drain.
    [GeneratedRegex(@"Capacity:\s*(?<cap>\d+),.*?Computed drain:\s*(?<drain>[0-9.]+)")]
    private static partial Regex CapacityPattern();

    [GeneratedRegex(@"^(?<name>[A-Za-z][A-Za-z0-9 ]*?):\s+(?<mah>[0-9]+(?:\.[0-9]+)?(?:[eE]-?[0-9]+)?)(?:[^(]*\((?<parts>[^)]*)\))?")]
    private static partial Regex PowerLinePattern();

    [GeneratedRegex(@"\sapps:\s*(?<apps>[0-9]+(?:\.[0-9]+)?(?:[eE]-?[0-9]+)?)")]
    private static partial Regex AppsSharePattern();

    [GeneratedRegex(@"^[a-z_]+=")]
    private static partial Regex BreakdownLinePattern();

    // The lookbehind skips per-state figures such as "cpu:fg=169", which are part of "cpu=222".
    [GeneratedRegex(@"(?<![\w:])(?<key>[a-z_]+)=(?<value>[0-9]+(?:\.[0-9]+)?(?:[eE]-?[0-9]+)?)")]
    private static partial Regex PowerPartPattern();

    [GeneratedRegex(@"^u(?<user>\d+)(?<kind>[ai])(?<id>\d+)$")]
    private static partial Regex UidTokenPattern();

    [GeneratedRegex(@"package:(?<pkg>[A-Za-z0-9_.]+)\s+uid:(?<uid>\d+)")]
    private static partial Regex PackageUidPattern();

    // No word boundary after the unit: app ops write durations run together ("7h17m19s247ms").
    [GeneratedRegex(@"(?<n>\d+)(?<unit>ms|d|h|m|s)")]
    private static partial Regex DurationPartPattern();

    // `dumpsys netstats --full --uid`, "UID stats" section only (the "UID tag stats" after it would
    // count the same bytes again under socket tags). Each identity line names the network type, uid
    // and set (DEFAULT is background, FOREGROUND foreground); the "st=<unix> rb= tb=" bucket lines
    // under it hold bytes received and sent in that time slot.
    public static List<UidTraffic> ParseNetstatsUid(string output, DateTimeOffset since)
    {
        var totals = new Dictionary<(int Uid, NetworkKind Network, bool Foreground), long>();
        var sinceSeconds = since.ToUnixTimeSeconds();
        (int Uid, NetworkKind Network, bool Foreground)? current = null;
        var inUidSection = false;

        foreach (var raw in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.EndsWith("stats:", StringComparison.Ordinal))
            {
                inUidSection = line == "UID stats:";
                current = null;
                continue;
            }
            if (!inUidSection)
                continue;

            if (NetstatsIdentPattern().Match(line) is { Success: true } ident)
            {
                var foreground = ident.Groups["set"].Value switch { "FOREGROUND" => true, "DEFAULT" => false, _ => (bool?)null };
                current = foreground is { } fg && ident.Groups["tag"].Value == "0x0"
                    ? (int.Parse(ident.Groups["uid"].Value, CultureInfo.InvariantCulture), NetworkOf(ident.Groups["type"].Value), fg)
                    : null;
            }
            else if (current is { } key &&
                     (NetstatsBucketPattern().Match(line) is { Success: true } known ? known : OldNetstatsBucketPattern().Match(line))
                     is { Success: true } bucket &&
                     long.Parse(bucket.Groups["st"].Value, CultureInfo.InvariantCulture) >= sinceSeconds)
            {
                var bytes = long.Parse(bucket.Groups["rb"].Value, CultureInfo.InvariantCulture)
                            + long.Parse(bucket.Groups["tb"].Value, CultureInfo.InvariantCulture);
                totals[key] = totals.GetValueOrDefault(key) + bytes;
            }
        }
        return totals.Select(kv => new UidTraffic(kv.Key.Uid, kv.Key.Network, kv.Key.Foreground, kv.Value)).ToList();
    }

    // Android 16 writes the type as ConnectivityManager's number: 0 is mobile, 1 is Wi-Fi.
    private static NetworkKind NetworkOf(string type) => type switch
    {
        "WIFI" or "1" => NetworkKind.Wifi,
        "MOBILE" or "0" => NetworkKind.Mobile,
        _ => NetworkKind.Other
    };

    // The identity can list several networks ("[{type=MOBILE, ...}, {...}]"); the first one's type
    // is the network kind, the same for all of them.
    [GeneratedRegex(@"^ident=\[[{\[]type=(?<type>[A-Z_0-9]+).*\buid=(?<uid>-?\d+) set=(?<set>[A-Z_]+) tag=(?<tag>0x[0-9a-f]+)")]
    private static partial Regex NetstatsIdentPattern();

    [GeneratedRegex(@"^st=(?<st>\d+) rb=(?<rb>\d+) rp=\d+ tb=(?<tb>\d+)")]
    private static partial Regex NetstatsBucketPattern();

    // Android 4 spells the fields out and gives the start in milliseconds, whose last three digits are dropped.
    [GeneratedRegex(@"^bucketStart=(?<st>\d+)\d{3} activeTime=\d+ rxBytes=(?<rb>\d+) rxPackets=\d+ txBytes=(?<tb>\d+)")]
    private static partial Regex OldNetstatsBucketPattern();

    // `cmd netpolicy list restrict-background-blacklist`: "Restrict background blacklisted UIDs: 10123 10124"
    // or "...: none". Newer Android says "denylisted"; only the numbers matter.
    public static HashSet<int> ParseUidList(string output)
    {
        var colon = output.IndexOf(':');
        return colon < 0
            ? []
            : output[(colon + 1)..].Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var uid) ? uid : (int?)null)
                .OfType<int>()
                .ToHashSet();
    }

    // `dumpsys appops`: when each app last used each op. Android 8/9 write it on one line,
    // "CAMERA: mode=0; time=+2h3m4s5ms ago"; Android 10+ put the op on its own line,
    // "CAMERA (allow):", and the times below it, "Access: [fg-s] 2024-05-01 10:00:00 (-2h3m4s5ms)".
    // Only "Package" sections count (the "Uid" ones repeat modes without times), and only the
    // most recent use per app and category is kept.
    public static Dictionary<string, Dictionary<PrivacyCategory, TimeSpan>> ParseAppOps(string output)
    {
        var result = new Dictionary<string, Dictionary<PrivacyCategory, TimeSpan>>(StringComparer.Ordinal);
        string? package = null;
        PrivacyCategory? opCategory = null;

        void Record(PrivacyCategory category, TimeSpan ago)
        {
            if (package is null)
                return;
            if (!result.TryGetValue(package, out var uses))
                result[package] = uses = [];
            if (!uses.TryGetValue(category, out var known) || ago < known)
                uses[category] = ago;
        }

        foreach (var raw in output.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (AppOpsPackagePattern().Match(line) is { Success: true } p)
            {
                package = p.Groups["pkg"].Value;
                opCategory = null;
            }
            else if (line.StartsWith("Uid ", StringComparison.Ordinal))
            {
                package = null;
                opCategory = null;
            }
            else if (AppOpsInlinePattern().Match(line) is { Success: true } inline)
            {
                opCategory = null;
                if (PrivacyCategories.OfAppOp(inline.Groups["op"].Value) is { } category)
                    Record(category, ParseDuration(inline.Groups["ago"].Value));
            }
            else if (AppOpsHeaderPattern().Match(line) is { Success: true } header)
                opCategory = PrivacyCategories.OfAppOp(header.Groups["op"].Value);
            else if (opCategory is { } current && line.StartsWith("Access:", StringComparison.Ordinal) &&
                     AppOpsAgoPattern().Match(line) is { Success: true } ago)
                Record(current, ParseDuration(ago.Groups["ago"].Value));
        }
        return result;
    }

    [GeneratedRegex(@"^Package (?<pkg>[A-Za-z0-9_.]+):$")]
    private static partial Regex AppOpsPackagePattern();

    [GeneratedRegex(@"^(?<op>[A-Z_]+): mode=\w+;.*?(?<!reject)\btime=\+(?<ago>[0-9dhms]+) ago")]
    private static partial Regex AppOpsInlinePattern();

    [GeneratedRegex(@"^(?<op>[A-Z_]+) \(\w+\):$")]
    private static partial Regex AppOpsHeaderPattern();

    [GeneratedRegex(@"\(-(?<ago>[0-9dhms]+)\)")]
    private static partial Regex AppOpsAgoPattern();

    // `du -k` lines: "<kilobytes><tab><path>".
    public static List<FolderUsage> ParseDu(string output)
    {
        var result = new List<FolderUsage>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tab = line.IndexOfAny(['\t', ' ']);
            if (tab > 0 && long.TryParse(line[..tab], out var kb))
                result.Add(new FolderUsage(line[(tab + 1)..].Trim(), kb * 1024));
        }
        return result;
    }

    // `stat -c '%s|%Y|%n'` lines: size, modification time in Unix seconds, path. The path goes
    // last because it is the only field that can itself contain "|".
    public static List<(string Path, long Bytes, DateTimeOffset Modified)> ParseStatLines(string output)
    {
        var result = new List<(string, long, DateTimeOffset)>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('|', 3);
            if (parts.Length == 3 && long.TryParse(parts[0], out var size) && long.TryParse(parts[1], out var seconds))
                result.Add((parts[2], size, DateTimeOffset.FromUnixTimeSeconds(seconds)));
        }
        return result;
    }

    // Android 4's `ls -l` / `ls -lR` after a line with the phone's time zone. Sizes are whole bytes and
    // times whole minutes; with -R each folder's files follow a "<folder>:" line.
    public static List<(string Path, long Bytes, DateTimeOffset Modified)> ParseToolboxListing(string output, string directory)
    {
        var result = new List<(string, long, DateTimeOffset)>();
        var lines = output.Replace("\r\n", "\n").Split('\n');
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(lines[0].Trim(), out var found) ? found : TimeZoneInfo.Local;
        var folder = directory;
        foreach (var line in lines.Skip(1))
        {
            if (ToolboxFilePattern().Match(line) is { Success: true } m)
            {
                var local = DateTime.ParseExact(m.Groups["time"].Value, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                result.Add(($"{folder}/{m.Groups["name"].Value}", long.Parse(m.Groups["size"].Value, CultureInfo.InvariantCulture),
                    new DateTimeOffset(local, zone.GetUtcOffset(local))));
            }
            else if (line.StartsWith(directory, StringComparison.Ordinal) && line.EndsWith(':'))
            {
                folder = line[..^1].TrimEnd('/').Replace("//", "/");
            }
        }
        return result;
    }

    public static IReadOnlyList<(string Name, bool IsDirectory)> ParseToolboxNames(string output) =>
        output.Replace("\r\n", "\n").Split('\n')
            .Select(line => ToolboxEntryPattern().Match(line))
            .Where(m => m.Success && m.Groups["name"].Value is not ("." or ".."))
            .Select(m => (m.Groups["name"].Value, m.Groups["type"].Value == "d"))
            .ToList();

    // Paths named on the command line are listed in order but by file name only, so the sizes can be
    // matched to them only when none is missing.
    public static IEnumerable<(string Path, long Size)> ParseToolboxSizes(string output, IReadOnlyList<string> paths)
    {
        var sizes = output.Replace("\r\n", "\n").Split('\n')
            .Select(line => ToolboxFilePattern().Match(line))
            .Where(m => m.Success)
            .Select(m => long.Parse(m.Groups["size"].Value, CultureInfo.InvariantCulture))
            .ToList();
        return sizes.Count == paths.Count ? paths.Zip(sizes) : [];
    }

    // Only files have a size column, and a link's target is not part of its name.
    [GeneratedRegex(@"^(?<type>[a-z-])[rwxsStT-]{9}\s+\S+\s+\S+\s+(?:[\d, ]+ )?\d{4}-\d\d-\d\d \d\d:\d\d (?<name>.+?)(?: -> .*)?$")]
    private static partial Regex ToolboxEntryPattern();

    [GeneratedRegex(@"^-[rwxsStT-]{9}\s+\S+\s+\S+\s+(?<size>\d+) (?<time>\d{4}-\d\d-\d\d \d\d:\d\d) (?<name>.+)$")]
    private static partial Regex ToolboxFilePattern();

    // `content query --projection a:b:c`: "Row: N a=…, b=…, c=…" per row, "No result found." when
    // empty. Values are not escaped, so a field is read up to ", <next field>=" and the last one to
    // the end of the row, continuation lines included: put the free-text field (an SMS body, a
    // contact name) last in the projection.
    public static List<Dictionary<string, string?>> ParseContentRows(string output, IReadOnlyList<string> projection)
    {
        var rows = new List<string>();
        foreach (var line in output.Replace("\r\n", "\n").Split('\n'))
        {
            if (ContentRowPattern().Match(line) is { Success: true } m)
                rows.Add(line[m.Length..]);
            else if (rows.Count > 0)
                rows[^1] += "\n" + line;
        }

        var result = new List<Dictionary<string, string?>>();
        foreach (var row in rows)
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            var position = 0;
            for (var i = 0; i < projection.Count && position >= 0; i++)
            {
                var prefix = projection[i] + "=";
                if (string.CompareOrdinal(row, position, prefix, 0, prefix.Length) != 0)
                    break;
                position += prefix.Length;

                var end = i + 1 < projection.Count ? row.IndexOf($", {projection[i + 1]}=", position, StringComparison.Ordinal) : row.Length;
                if (end < 0)
                    break;
                var value = row[position..end].TrimEnd('\n');
                values[projection[i]] = value == "NULL" ? null : value;
                position = end + 2;
            }
            if (values.Count == projection.Count)
                result.Add(values);
        }
        return result;
    }

    // A content provider that refuses the shell user answers with an exception instead of rows.
    public static bool IsContentAccessDenied(string output) =>
        output.Contains("Permission Denial", StringComparison.Ordinal) ||
        output.Contains("SecurityException", StringComparison.Ordinal) ||
        output.Contains("Error while accessing provider", StringComparison.Ordinal);

    [GeneratedRegex(@"^Row: \d+ ")]
    private static partial Regex ContentRowPattern();

    // `settings get secure enabled_accessibility_services` (and the notification-listener
    // setting): "pkg/.Service:pkg2/pkg2.Other", or "null" when none is enabled.
    public static HashSet<string> ParseComponentList(string output)
    {
        var value = output.Trim();
        if (value.Length == 0 || value == "null")
            return [];
        return value.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(component => component.Split('/')[0])
            .Where(package => PackageNamePattern().IsMatch(package))
            .ToHashSet(StringComparer.Ordinal);
    }

    // `dumpsys device_policy`: active admins are the component lines indented under an
    // "Enabled Device Admins (User N, …):" header; other sections also print components.
    public static HashSet<string> ParseDeviceAdmins(string output)
    {
        var admins = new HashSet<string>(StringComparer.Ordinal);
        int? sectionIndent = null;
        foreach (var line in output.Split('\n'))
        {
            var indent = line.Length - line.TrimStart().Length;
            if (line.TrimStart().StartsWith("Enabled Device Admins", StringComparison.Ordinal))
            {
                sectionIndent = indent;
                continue;
            }
            if (sectionIndent is not { } header || line.Trim().Length == 0)
                continue;
            if (indent <= header)
            {
                sectionIndent = null;
                continue;
            }
            if (AdminComponentPattern().Match(line) is { Success: true } m)
                admins.Add(m.Groups["package"].Value);
        }
        return admins;
    }

    // `dumpsys meminfo`, "Total PSS by OOM adjustment" section: a group line ("    475,187K: Cached")
    // followed by its processes ("        144,292K: com.app:search (pid 6642 / activities)"), then
    // the totals at the end ("Total RAM: 1,904,000K (status normal)", "Free RAM: 977,819K
    // (475,187K cached pss + …)"). Null when the totals are missing, as after a dump timeout.
    public static MemoryUse? ParseMemoryUse(string output)
    {
        var processes = new List<ProcessMemory>();
        long? total = null, free = null, used = null;
        long cached = 0;
        var inSection = false;
        var state = ProcessState.Other;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("Total PSS by OOM adjustment", StringComparison.Ordinal))
            {
                inSection = true;
                continue;
            }
            if (trimmed.StartsWith("Total PSS by", StringComparison.Ordinal))
                inSection = false;

            if (trimmed.StartsWith("Total RAM:", StringComparison.Ordinal))
                total = KilobytesAfter(trimmed, "Total RAM:");
            else if (trimmed.StartsWith("Used RAM:", StringComparison.Ordinal))
                used = KilobytesAfter(trimmed, "Used RAM:");
            else if (trimmed.StartsWith("Free RAM:", StringComparison.Ordinal))
            {
                free = KilobytesAfter(trimmed, "Free RAM:");
                var pss = MemCachedPattern().Match(trimmed);
                if (pss.Success)
                    cached = ParseKilobytes(pss.Groups["kb"].Value);
            }

            if (!inSection)
                continue;
            // Numbers are right-aligned, so indentation does not tell a group from a process; only
            // processes carry a pid, and each belongs to the group above it.
            if (MemProcessPattern().Match(line) is { Success: true } process)
                processes.Add(new ProcessMemory(process.Groups["name"].Value, int.Parse(process.Groups["pid"].Value),
                    ParseKilobytes(process.Groups["kb"].Value), state));
            else if (MemGroupPattern().Match(line) is { Success: true } group)
                state = ToProcessState(group.Groups["name"].Value);
        }

        // The Xperia E1's kernel reports more free memory than the phone has; what is used is still right.
        if (free > total)
            free = total - Math.Min(used ?? 0, total.Value);

        return total is { } t && free is { } f
            ? new MemoryUse(t, f, processes) { CachedBytes = cached }
            : null;
    }

    private static ProcessState ToProcessState(string group) => group switch
    {
        "Native" => ProcessState.Native,
        "System" => ProcessState.System,
        "Persistent" or "Persistent Service" => ProcessState.Persistent,
        "Foreground" => ProcessState.Foreground,
        "Visible" => ProcessState.Visible,
        "Perceptible" or "Perceptible Low" or "Perceptible Medium" or "Heavy Weight" or "Backup" => ProcessState.Perceptible,
        "A Services" or "B Services" => ProcessState.Service,
        "Home" => ProcessState.Home,
        "Previous" => ProcessState.Previous,
        "Cached" => ProcessState.Cached,
        _ => ProcessState.Other
    };

    private static long KilobytesAfter(string line, string label) =>
        MemKilobytesPattern().Match(line[label.Length..]) is { Success: true } m ? ParseKilobytes(m.Groups["kb"].Value) : 0;

    // Grouping separators depend on the phone's locale: "1,904,000", "1.904.000" or "1 904 000".
    private static long ParseKilobytes(string text) =>
        long.Parse(new string(text.Where(char.IsDigit).ToArray()), CultureInfo.InvariantCulture) * 1024;

    [GeneratedRegex(@"^\s+(?<kb>\d[\d,. ]*?) ?[Kk]B?: (?<name>\S+) \(pid (?<pid>\d+)")]
    private static partial Regex MemProcessPattern();

    [GeneratedRegex(@"^\s+(?<kb>\d[\d,. ]*?) ?[Kk]B?: (?<name>[A-Za-z][A-Za-z ]*?)\s*(\(|$)")]
    private static partial Regex MemGroupPattern();

    [GeneratedRegex(@"^\s*(?<kb>\d[\d,. ]*)[Kk]")]
    private static partial Regex MemKilobytesPattern();

    [GeneratedRegex(@"\(\s*(?<kb>\d[\d,. ]*?)K? cached pss")]
    private static partial Regex MemCachedPattern();

    // `dumpsys usagestats`, the app-standby section ("Package idle stats" up to Android 9, "User 0 App
    // Standby States" later): one line per package with the time since Android last counted it as
    // used. Android 8-9 write "lastUsedElapsed=+15d1h41m30s552ms", later versions "used=+…" and
    // "usedByUser=", which leaves out notifications and syncs and is preferred. "<uninitialized>"
    // means no use on record and becomes null. Only the first user's line counts.
    public static Dictionary<string, TimeSpan?> ParseAppIdle(string output)
    {
        var result = new Dictionary<string, TimeSpan?>(StringComparer.Ordinal);
        var inSection = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("Package idle stats", StringComparison.Ordinal) ||
                trimmed.EndsWith("App Standby States:", StringComparison.Ordinal))
            {
                inSection = true;
                continue;
            }

            var package = inSection ? AppIdlePackagePattern().Match(line) : Match.Empty;
            if (!package.Success || result.ContainsKey(package.Groups["package"].Value))
                continue;

            var fields = AppIdleFieldPattern().Matches(line)
                .GroupBy(f => f.Groups["key"].Value)
                .ToDictionary(g => g.Key, g => g.First().Groups["value"].Value, StringComparer.Ordinal);
            var keys = new[] { "usedByUser", "lastUsedByUserElapsed", "used", "lastUsedElapsed" };
            // "never" and other words carry no duration; the next, coarser field still does.
            var value = keys.Select(fields.GetValueOrDefault)
                .FirstOrDefault(v => v is not null && AppIdleDurationPattern().IsMatch(v));
            if (value is not null)
                result[package.Groups["package"].Value] = value.StartsWith('-') ? TimeSpan.Zero : ParseDuration(value);
            else if (keys.Any(k => fields.GetValueOrDefault(k) == "<uninitialized>"))
                result[package.Groups["package"].Value] = null;
        }
        return result;
    }

    [GeneratedRegex(@"^\s+package=(?<package>[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+)\s")]
    private static partial Regex AppIdlePackagePattern();

    [GeneratedRegex(@"(?<key>[A-Za-z]+)=(?<value>\S+)")]
    private static partial Regex AppIdleFieldPattern();

    [GeneratedRegex(@"^[+-]?\d")]
    private static partial Regex AppIdleDurationPattern();

    // `cmd package query-activities --brief …LAUNCHER`: one "pkg/.Activity" line per match among
    // lines of resolver details. Null when the phone does not know the command (before Android 7).
    public static HashSet<string>? ParseLauncherPackages(string output)
    {
        if (output.Contains("Unknown command", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("Error", StringComparison.Ordinal))
            return null;

        var packages = output.Split('\n')
            .Select(l => LauncherComponentPattern().Match(l))
            .Where(m => m.Success)
            .Select(m => m.Groups["package"].Value)
            .ToHashSet(StringComparer.Ordinal);
        // An empty answer is a phone that printed something else, not a phone with no apps.
        return packages.Count == 0 ? null : packages;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+$")]
    private static partial Regex PackageNamePattern();

    [GeneratedRegex(@"^\s+(?<package>[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+)/[\w.$]+:\s*$")]
    private static partial Regex AdminComponentPattern();

    [GeneratedRegex(@"^\s*(?<package>[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+)/[\w.$]+\s*$")]
    private static partial Regex LauncherComponentPattern();

    // adb install reports its outcome in text: a "Success" line, or "Failure [INSTALL_FAILED_…]"
    // (sometimes prefixed "adb: failed to install x.apk:"). Returns the reason, or null on success.
    // Output with neither is a failure too, e.g. adb's own error for a missing file.
    public static string? ParseInstallFailure(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Any(l => l == "Success"))
            return null;

        if (lines.Select(l => InstallFailurePattern().Match(l)).FirstOrDefault(m => m.Success) is { } failure)
            return failure.Groups["reason"].Value;
        return lines.LastOrDefault() ?? "adb gave no answer.";
    }

    [GeneratedRegex(@"Failure \[(?<reason>[^\]]+)\]")]
    private static partial Regex InstallFailurePattern();

    // From "pm path <package>": one "package:<apk path>" line per APK, the base APK first and
    // then any splits. Empty when the package has no APK on the device.
    public static IReadOnlyList<string> ParsePmPath(string output) =>
        Lines(output)
            .Where(line => line.StartsWith("package:/", StringComparison.Ordinal))
            .Select(line => line["package:".Length..])
            .ToList();

    // From the package dump filtered to "  Package [name] (hash):" headers and the user-0 lines
    // that say "enabled=4" (disabled until used): each such line belongs to the header above it.
    public static HashSet<string> ParseDisabledUntilUsed(string output)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        string? current = null;
        foreach (var line in Lines(output))
        {
            if (line.StartsWith("Package [", StringComparison.Ordinal) && line.IndexOf(']') is > 9 and var end)
                current = line[9..end];
            else if (current is not null && line.StartsWith("User 0:", StringComparison.Ordinal) && line.Contains(" enabled=4 "))
                result.Add(current);
        }
        return result;
    }

    // From "pm list packages -i <filter>": "package:<name>  installer=<store or null>" per match.
    // The filter is a substring, so the exact package has to be picked out of the lines.
    public static string? ParseInstaller(string output, string package) =>
        Lines(output)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2 && parts[0] == $"package:{package}" && parts[1].StartsWith("installer=", StringComparison.Ordinal))
            .Select(parts => parts[1]["installer=".Length..])
            .Select(installer => installer is "" or "null" ? null : installer)
            .FirstOrDefault();

    // From "pm list packages -f": package:<apk path>=<package>. A package known to the system
    // but with no APK on the device (e.g. a preload stub that was removed) is listed with the
    // literal path "null" and left out.
    public static Dictionary<string, string> ParsePackagePaths(string output)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            if (!line.StartsWith("package:", StringComparison.Ordinal))
                continue;

            var value = line["package:".Length..];
            var eq = value.LastIndexOf('=');
            if (eq < 0)
                continue;

            var path = value[..eq];
            var pkg = value[(eq + 1)..];
            if (pkg.Length > 0 && path.StartsWith('/'))
                result[pkg] = path;
        }
        return result;
    }

    public static Dictionary<string, string> ParseGetProp(string output)
    {
        // Lines look like: [ro.product.model]: [Pixel 7]
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            var sep = line.IndexOf("]: [", StringComparison.Ordinal);
            if (sep < 0 || line.Length == 0 || line[0] != '[')
                continue;

            var key = line[1..sep];
            var valStart = sep + 4;
            var end = line.LastIndexOf(']');
            if (end <= valStart)
            {
                result[key] = string.Empty;
                continue;
            }
            result[key] = line[valStart..end];
        }
        return result;
    }

    public static BatteryReport ParseBattery(string output)
    {
        int? level = null, temp = null, voltage = null;
        string? status = null, health = null, technology = null;

        foreach (var line in Lines(output))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
                continue;

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();

            switch (key)
            {
                case "level": level = ParseInt(value); break;
                case "temperature": temp = ParseInt(value); break;
                case "voltage": voltage = ParseInt(value); break;
                case "status": status = BatteryStatus(ParseInt(value)); break;
                case "health": health = BatteryHealth(ParseInt(value)); break;
                case "technology": technology = value.Length > 0 ? value : null; break;
            }
        }

        return new BatteryReport
        {
            LevelPercent = level,
            TemperatureDeciCelsius = temp,
            VoltageMilliVolts = voltage,
            Status = status,
            Health = health,
            Technology = technology
        };
    }

    // From "ls -1Ap": one entry per line, directories end with a trailing slash. We avoid
    // parsing the columnar "ls -la" because its layout varies across toybox/busybox builds.
    public static IReadOnlyList<(string Name, bool IsDirectory)> ParseLsNames(string output)
    {
        var result = new List<(string, bool)>();
        foreach (var line in Lines(output))
        {
            if (line is "./" or "../" or "." or "..")
                continue;
            if (line.Contains("Permission denied") || line.Contains("No such file"))
                continue;

            var isDir = line.EndsWith('/');
            var name = isDir ? line[..^1] : line;
            if (name.Length > 0)
                result.Add((name, isDir));
        }
        return result;
    }

    // "stat -c '%s|%n'" prints "<size>|<path>" per file.
    public static IEnumerable<(string Path, long Size)> ParseStatSizes(string output)
    {
        foreach (var line in Lines(output))
        {
            var bar = line.IndexOf('|');
            if (bar <= 0)
                continue;
            if (long.TryParse(line[..bar], out var size))
                yield return (line[(bar + 1)..], size);
        }
    }

    // /proc/meminfo lines look like "MemTotal:       11408716 kB" (values in kibibytes).
    public static MemoryReport ParseMemInfo(string output)
    {
        long? total = null, available = null, reclaimable = null;
        foreach (var line in Lines(output))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
                continue;

            var key = line[..colon].Trim();
            if (key is not ("MemTotal" or "MemAvailable" or "MemFree" or "Buffers" or "Cached"))
                continue;

            var digits = new string(line[(colon + 1)..].Where(char.IsDigit).ToArray());
            var kib = ParseLong(digits);
            if (kib is null)
                continue;

            if (key == "MemTotal") total = kib * 1024;
            else if (key == "MemAvailable") available = kib * 1024;
            else reclaimable = (reclaimable ?? 0) + kib * 1024;
        }

        // Kernels before 3.14 have no MemAvailable; what is free or cached is the usual estimate.
        available ??= reclaimable;
        // The Xperia E1's kernel reports three times more free memory than the phone has.
        if (available > total)
            available = null;

        return new MemoryReport { TotalBytes = total, AvailableBytes = available };
    }

    public static StorageReport ParseDf(string output)
    {
        foreach (var line in Lines(output))
        {
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Android 4 has its own layout: mount  size  used  free  block size, as "603.7M".
            if (tokens.Length == 5 && tokens[0].StartsWith("/data", StringComparison.Ordinal)
                && ParseSize(tokens[1]) is { } size)
                return new StorageReport { TotalBytes = size, UsedBytes = ParseSize(tokens[2]), FreeBytes = ParseSize(tokens[3]) };

            // Some devices mount the queried /data as /data/user/0, so match any /data* mount
            // (the header line ends in "on" and is skipped).
            if (tokens.Length < 6 || !tokens[^1].StartsWith("/data", StringComparison.Ordinal))
                continue;

            // columns from the end: mount  use%  available  used  1K-blocks  filesystem...
            var blocks = ParseLong(tokens[^5]);
            var used = ParseLong(tokens[^4]);
            var available = ParseLong(tokens[^3]);
            if (blocks is null)
                continue;

            const long kib = 1024;
            return new StorageReport
            {
                TotalBytes = blocks * kib,
                UsedBytes = used * kib,
                FreeBytes = available * kib
            };
        }

        return new StorageReport();
    }

    private static long? ParseSize(string text)
    {
        var power = "KMGT".IndexOf(text[^1]) + 1;
        return double.TryParse(power > 0 ? text[..^1] : text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? (long)(value * Math.Pow(1024, power))
            : null;
    }

    // "wm size" / "wm density" print "Physical size: 1080x2400" — return the part after ':'.
    public static string? ValueAfterColon(string output)
    {
        foreach (var line in Lines(output))
        {
            var colon = line.IndexOf(':');
            if (colon >= 0)
                return line[(colon + 1)..].Trim();
        }
        return null;
    }

    // Pulls the IPv4 address out of `ip -o -f inet addr show wlan0` ("... inet 192.168.1.23/24 ...")
    // or the older `ifconfig wlan0` ("inet addr:192.168.1.23 ..." / "inet 192.168.1.23 ..."). Loopback
    // is skipped so a stray lo line never wins.
    public static string? ParseWlanIp(string output)
    {
        foreach (var line in Lines(output))
        {
            var tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < tokens.Length - 1; i++)
            {
                if (!tokens[i].Equals("inet", StringComparison.Ordinal))
                    continue;

                var candidate = tokens[i + 1];
                if (candidate.StartsWith("addr:", StringComparison.Ordinal))
                    candidate = candidate["addr:".Length..];
                var slash = candidate.IndexOf('/');
                if (slash >= 0)
                    candidate = candidate[..slash];

                if (IsIpv4(candidate) && !candidate.StartsWith("127.", StringComparison.Ordinal))
                    return candidate;
            }
        }
        return null;
    }

    private static bool IsIpv4(string value)
    {
        var parts = value.Split('.');
        if (parts.Length != 4)
            return false;
        foreach (var part in parts)
            if (!byte.TryParse(part, out _))
                return false;
        return true;
    }

    // /proc/uptime starts with the uptime in seconds as a decimal.
    public static double? ParseUptimeSeconds(string output)
    {
        var token = Lines(output).FirstOrDefault()?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return double.TryParse(token, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
    }

    // App-op state per (package, op) from a script that prints "@package OP" before each
    // `appops get package OP`. That command prints the uid's mode first, as "Uid mode: OP: mode",
    // when one is set (it overrides the package's), then "OP: mode; time=+5m2s ago; ..." for the
    // package; "No operations." means the op was never set or used.
    public static Dictionary<(string Package, string Op), AppOpState> ParseAppOpQueries(string output)
    {
        var result = new Dictionary<(string, string), AppOpState>();
        (string Package, string Op)? current = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('@'))
            {
                var parts = line[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                current = parts.Length == 2 ? (parts[0], parts[1]) : null;
                if (current is { } key)
                    result[key] = new AppOpState("default", false, null);
                continue;
            }
            if (current is not { } at)
                continue;

            var isUid = line.StartsWith("Uid mode:", StringComparison.Ordinal);
            var body = isUid ? line["Uid mode:".Length..].Trim() : line;
            if (!body.StartsWith(at.Op + ":", StringComparison.Ordinal))
                continue;

            var fields = body[(at.Op.Length + 1)..].Split(';', StringSplitOptions.TrimEntries);
            var mode = fields[0];
            var time = fields.FirstOrDefault(f => f.StartsWith("time=", StringComparison.Ordinal));
            var lastUsed = time is null ? (TimeSpan?)null : ParseDuration(time["time=".Length..]);
            var previous = result[at];
            result[at] = isUid
                ? previous with { Mode = mode, IsUidMode = true }
                // The uid's mode, printed first, decides; the package line still carries the time.
                : previous.IsUidMode
                    ? previous with { LastUsed = lastUsed ?? previous.LastUsed }
                    : new AppOpState(mode, false, lastUsed);
        }
        return result;
    }

    // `cmd package query-receivers --brief -a <action>`: each receiver is a "package/.Class" line
    // under a "Receiver #n:" header; the lines with "=" are its filter's details.
    // Android 4 cannot be asked who receives a broadcast, but its package dump lists every filter:
    // "      <action>:" followed by "        <hash> <package>/<class> filter <hash>" lines.
    public static string ReceiversInDump(string output, string action)
    {
        var components = new List<string>();
        bool inReceivers = false, inAction = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r', ' ');
            if (line.EndsWith("Resolver Table:", StringComparison.Ordinal))
                inReceivers = line.StartsWith("Receiver", StringComparison.Ordinal);
            else if (line.EndsWith(':'))
                inAction = inReceivers && line.Trim() == action + ":";
            else if (inAction && line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, var component, "filter", ..])
                components.Add(component);
        }
        return string.Join('\n', components);
    }

    public static Dictionary<string, List<string>> ParseReceivers(string output)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            var slash = line.IndexOf('/');
            if (slash <= 0 || line.Contains('=') || line.Contains(' '))
                continue;
            var package = line[..slash];
            if (!PackageNamePattern().IsMatch(package))
                continue;
            if (!result.TryGetValue(package, out var components))
                result[package] = components = [];
            if (!components.Contains(line))
                components.Add(line);
        }
        return result;
    }

    private static int? ParseInt(string value)
        => int.TryParse(value, out var n) ? n : null;

    private static long? ParseLong(string value)
        => long.TryParse(value, out var n) ? n : null;

    private static string? BatteryStatus(int? code) => code switch
    {
        2 => "Charging",
        3 => "Discharging",
        4 => "Not charging",
        5 => "Full",
        1 => "Unknown",
        _ => null
    };

    private static string? BatteryHealth(int? code) => code switch
    {
        2 => "Good",
        3 => "Overheat",
        4 => "Dead",
        5 => "Over voltage",
        6 => "Failure",
        7 => "Cold",
        1 => "Unknown",
        _ => null
    };
}

internal sealed record AppOpState(string Mode, bool IsUidMode, TimeSpan? LastUsed);
