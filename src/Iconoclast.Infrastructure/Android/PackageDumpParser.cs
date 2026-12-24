using System.Globalization;
using System.Text.RegularExpressions;
using Iconoclast.Domain.Applications;

namespace Iconoclast.Infrastructure.Android;

// Parses `dumpsys package <name>`. The output is an indented report with several top-level
// sections ("Permissions:", "Packages:", "Hidden system packages:", ...); only "Packages:" — the
// installed copy — describes the app as it runs now, so everything else is ignored.
internal static partial class PackageDumpParser
{
    private const string AndroidPrefix = "android.permission.";

    // Android's "dangerous" permissions: granted at runtime, so they can also be revoked.
    private static readonly HashSet<string> Dangerous = new(StringComparer.Ordinal)
    {
        "ACCESS_FINE_LOCATION", "ACCESS_COARSE_LOCATION", "ACCESS_BACKGROUND_LOCATION", "ACCESS_MEDIA_LOCATION",
        "CAMERA", "RECORD_AUDIO", "BODY_SENSORS", "BODY_SENSORS_BACKGROUND", "ACTIVITY_RECOGNITION",
        "READ_CONTACTS", "WRITE_CONTACTS", "GET_ACCOUNTS",
        "READ_CALENDAR", "WRITE_CALENDAR",
        "READ_CALL_LOG", "WRITE_CALL_LOG", "PROCESS_OUTGOING_CALLS",
        "READ_PHONE_STATE", "READ_PHONE_NUMBERS", "CALL_PHONE", "ANSWER_PHONE_CALLS", "ADD_VOICEMAIL", "USE_SIP",
        "SEND_SMS", "RECEIVE_SMS", "READ_SMS", "RECEIVE_MMS", "RECEIVE_WAP_PUSH",
        "READ_EXTERNAL_STORAGE", "WRITE_EXTERNAL_STORAGE",
        "READ_MEDIA_IMAGES", "READ_MEDIA_VIDEO", "READ_MEDIA_AUDIO",
        "BLUETOOTH_SCAN", "BLUETOOTH_CONNECT", "NEARBY_WIFI_DEVICES", "UWB_RANGING", "POST_NOTIFICATIONS"
    };

    // Special-access permissions with similar reach (drawing over other apps, reading usage,
    // installing packages). Sensitive, but toggled in Settings rather than with pm revoke.
    private static readonly HashSet<string> SpecialAccess = new(StringComparer.Ordinal)
    {
        "SYSTEM_ALERT_WINDOW", "PACKAGE_USAGE_STATS", "REQUEST_INSTALL_PACKAGES", "MANAGE_EXTERNAL_STORAGE",
        "BIND_ACCESSIBILITY_SERVICE", "BIND_NOTIFICATION_LISTENER_SERVICE", "BIND_DEVICE_ADMIN"
    };

    // `dumpsys package <name>`: the "Packages:" section holds just that app.
    public static AppDetails Parse(string output) => ParseBlock(PackagesSection(output), SharedUserPermissions(output));

    // Before Android 6 apps that share a user id hold their permissions together, listed once under
    // "Shared users:" (its own dump section) instead of under each app.
    private static Dictionary<string, List<string>> SharedUserPermissions(string output)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        string? current = null;
        var inGranted = false;
        foreach (var line in Section(output, "Shared users:"))
        {
            if (SharedUserHeaderPattern().Match(line) is { Success: true } header)
            {
                current = header.Groups["name"].Value;
                inGranted = false;
            }
            else if (line.TrimEnd().EndsWith(':'))
                inGranted = line.Trim() == LegacyGrants;
            else if (inGranted && current is not null && RequestedPattern().Match(line.Trim()) is { Success: true } permission)
            {
                // Added only here: newer Android prints this section too, without these lists.
                if (!result.TryGetValue(current, out var held))
                    result[current] = held = [];
                held.Add(permission.Groups["name"].Value);
            }
        }
        return result;
    }

    public const string LegacyGrants = "grantedPermissions:";

    // `dumpsys package packages`: every installed app, one "  Package [name] (hash):" block each.
    // One call for the whole phone takes under a second, where one per app would take a minute.
    public static Dictionary<string, AppDetails> ParseAll(string output)
    {
        var result = new Dictionary<string, AppDetails>(StringComparer.Ordinal);
        var shared = SharedUserPermissions(output);
        string? current = null;
        var block = new List<string>();

        foreach (var line in PackagesSection(output))
        {
            if (PackageHeaderPattern().Match(line) is { Success: true } header)
            {
                if (current is not null)
                    result[current] = ParseBlock(block, shared);
                current = header.Groups["name"].Value;
                block = [];
                continue;
            }
            block.Add(line);
        }
        if (current is not null)
            result[current] = ParseBlock(block, shared);
        return result;
    }

    private static AppDetails ParseBlock(IEnumerable<string> lines, Dictionary<string, List<string>> sharedUsers)
    {
        // Before Android 6 permissions came with the install and could not be revoked one by one.
        var isLegacy = sharedUsers.Count > 0;
        var requested = new List<string>();
        var granted = new Dictionary<string, bool>(StringComparer.Ordinal);
        // Listed under "runtime permissions:" — which holds only those already asked about.
        var runtime = new HashSet<string>(StringComparer.Ordinal);
        string? listSection = null;

        string? versionName = null, installer = null;
        long? versionCode = null;
        int? minSdk = null, targetSdk = null;
        DateTime? firstInstalled = null, lastUpdated = null;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.EndsWith(':') && !line.Contains('='))
            {
                // "requested permissions:", "install permissions:", "runtime permissions:", or
                // any other sub-list, which ends the permission lists.
                listSection = line;
                continue;
            }

            // Newer Android appends qualifiers: "android.permission.X: restricted=true".
            if (listSection == "requested permissions:" && RequestedPattern().Match(line) is { Success: true } request)
            {
                requested.Add(request.Groups["name"].Value);
                continue;
            }

            if (listSection is "install permissions:" or "runtime permissions:" &&
                GrantPattern().Match(line) is { Success: true } grant)
            {
                var name = grant.Groups["name"].Value;
                // An app can hold the same permission in both lists; granted anywhere wins.
                granted[name] = granted.GetValueOrDefault(name) || grant.Groups["granted"].Value == "true";
                if (listSection == "runtime permissions:")
                    runtime.Add(name);
                continue;
            }

            if (listSection == LegacyGrants && RequestedPattern().Match(line) is { Success: true } legacy)
            {
                isLegacy = true;
                granted[legacy.Groups["name"].Value] = true;
                continue;
            }

            if (SharedUserPattern().Match(line) is { Success: true } user &&
                sharedUsers.TryGetValue(user.Groups["name"].Value, out var held))
                foreach (var name in held)
                    granted[name] = true;

            foreach (Match pair in KeyValuePattern().Matches(line))
            {
                var value = pair.Groups["value"].Value;
                switch (pair.Groups["key"].Value)
                {
                    case "versionName": versionName ??= line[(line.IndexOf('=') + 1)..].Trim(); break;
                    case "versionCode": versionCode ??= ParseLong(value); break;
                    case "minSdk": minSdk ??= (int?)ParseLong(value); break;
                    case "targetSdk": targetSdk ??= (int?)ParseLong(value); break;
                    case "firstInstallTime": firstInstalled ??= ParseTime(line); break;
                    case "lastUpdateTime": lastUpdated ??= ParseTime(line); break;
                    case "installerPackageName": installer ??= value is "null" ? null : value; break;
                }
            }
        }

        // Install-time permissions an app holds without listing them as requested still count.
        var names = requested.Concat(granted.Keys).Distinct(StringComparer.Ordinal);
        var permissions = names
            .Select(name => new AppPermission(
                name,
                granted.GetValueOrDefault(name),
                IsSensitive: InSet(Dangerous, name) || InSet(SpecialAccess, name),
                // A dangerous permission the user was never asked about is missing from the
                // runtime list, yet it can still be granted.
                IsRuntime: !isLegacy && (runtime.Contains(name) || InSet(Dangerous, name))))
            .OrderByDescending(p => p.IsSensitive)
            .ThenByDescending(p => p.Granted)
            .ThenBy(p => p.ShortName, StringComparer.Ordinal)
            .ToList();

        return new AppDetails
        {
            VersionName = versionName,
            VersionCode = versionCode,
            MinSdk = minSdk,
            TargetSdk = targetSdk,
            FirstInstalled = firstInstalled,
            LastUpdated = lastUpdated,
            Installer = installer,
            Permissions = permissions
        };
    }

    private static IEnumerable<string> PackagesSection(string output) => Section(output, "Packages:");

    private static IEnumerable<string> Section(string output, string title)
    {
        var inside = false;
        foreach (var line in output.Replace("\r", "").Split('\n'))
        {
            var topLevel = line.Length > 0 && !char.IsWhiteSpace(line[0]);
            if (topLevel)
            {
                if (inside)
                    yield break;
                inside = line.TrimEnd() == title;
                continue;
            }
            if (inside)
                yield return line;
        }
    }

    private static bool InSet(HashSet<string> set, string name) =>
        name.StartsWith(AndroidPrefix, StringComparison.Ordinal) && set.Contains(name[AndroidPrefix.Length..]);

    private static long? ParseLong(string value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    // "firstInstallTime=2024-12-05 07:31:24": the value contains a space, so it is read to line end.
    private static DateTime? ParseTime(string line) =>
        DateTime.TryParseExact(line[(line.IndexOf('=') + 1)..].Trim(), "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    [GeneratedRegex(@"(?<key>\w+)=(?<value>\S*)")]
    private static partial Regex KeyValuePattern();

    [GeneratedRegex(@"^  Package \[(?<name>[\w.]+)\]")]
    private static partial Regex PackageHeaderPattern();

    [GeneratedRegex(@"^  SharedUser \[(?<name>[\w.]+)\]")]
    private static partial Regex SharedUserHeaderPattern();

    // "sharedUser=SharedUserSetting{41b93180 android.uid.phone/1001}"
    [GeneratedRegex(@"^sharedUser=SharedUserSetting\{\w+ (?<name>[\w.]+)/\d+\}")]
    private static partial Regex SharedUserPattern();

    [GeneratedRegex(@"^(?<name>[\w.]+): granted=(?<granted>true|false)")]
    private static partial Regex GrantPattern();

    [GeneratedRegex(@"^(?<name>\w+(\.\w+)+)(:|$)")]
    private static partial Regex RequestedPattern();
}
