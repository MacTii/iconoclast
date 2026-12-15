using System.Text.Json;
using System.Text.RegularExpressions;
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
        long? total = null, available = null;
        foreach (var line in Lines(output))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
                continue;

            var key = line[..colon].Trim();
            if (key != "MemTotal" && key != "MemAvailable")
                continue;

            var digits = new string(line[(colon + 1)..].Where(char.IsDigit).ToArray());
            var kib = ParseLong(digits);
            if (kib is null)
                continue;

            if (key == "MemTotal") total = kib * 1024;
            else available = kib * 1024;
        }

        return new MemoryReport { TotalBytes = total, AvailableBytes = available };
    }

    public static StorageReport ParseDf(string output)
    {
        foreach (var line in Lines(output))
        {
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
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
