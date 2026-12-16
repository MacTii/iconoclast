using System.Globalization;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Security;

namespace Iconoclast.Application.Security;

// Turns a snapshot into findings. Not a virus scanner: it has no malware signatures. It looks for
// what stalkerware and banking trojans need to work (the powerful roles, reading texts, hiding
// their icon) in apps the user installed, and for phone settings that leave the door open.
// System apps are trusted here: they hold these roles by design and cannot be removed anyway.
public static class SecurityAnalyzer
{
    private const string PlayStore = "com.android.vending";
    private const string AndroidPrefix = "android.permission.";

    private static readonly string[] MessagePermissions = ["READ_SMS", "RECEIVE_SMS", "READ_CALL_LOG"];

    public static IReadOnlyList<SecurityFinding> Analyze(SecuritySnapshot snapshot, IEnumerable<InstalledApp> apps, DateOnly today)
    {
        var findings = new List<SecurityFinding>();
        AddDeviceFindings(snapshot, today, findings);

        var userApps = apps
            .Where(a => a.Type == AppType.User && a.State is AppState.Enabled or AppState.Disabled or AppState.Sleeping)
            .Select(a => a.PackageName);
        foreach (var package in userApps)
            AddAppFindings(snapshot, package, findings);

        return findings
            .OrderBy(f => f.Severity)
            .ThenBy(f => f.PackageName is null ? 0 : 1)
            .ThenBy(f => f.PackageName, StringComparer.Ordinal)
            .ToList();
    }

    private static void AddDeviceFindings(SecuritySnapshot s, DateOnly today, List<SecurityFinding> findings)
    {
        if (s.Rooted)
            findings.Add(new(FindingSeverity.High, "The phone is rooted",
                "A su binary or a debuggable build lets apps take full control of the system, past every permission."));

        if (DateOnly.TryParseExact(s.SecurityPatch, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var patch))
        {
            var months = (today.Year - patch.Year) * 12 + today.Month - patch.Month;
            if (months >= 12)
                findings.Add(new(months >= 24 ? FindingSeverity.High : FindingSeverity.Medium,
                    $"No security updates since {patch:MMMM yyyy}",
                    $"The last security patch is {(months < 24 ? "over a year" : $"{months / 12} years")} old. Flaws fixed since then stay open on this phone; "
                    + "keep it away from banking and from apps you do not trust."));
        }

        if (s.Encrypted == false)
            findings.Add(new(FindingSeverity.Medium, "Storage is not encrypted",
                "Anyone holding the phone can read its data without the screen lock code."));

        if (s.AppVerificationOn == false)
            findings.Add(new(FindingSeverity.Medium, "Play Protect app scanning is off",
                "Google does not check installed apps for known malware. Turn it on in the Play Store's Play Protect settings."));

        findings.Add(new(FindingSeverity.Info, "USB debugging is on",
            "Iconoclast needs it, but it also lets any trusted computer control the phone. Turn it off in Developer options when you are done."));
    }

    private static void AddAppFindings(SecuritySnapshot s, string package, List<SecurityFinding> findings)
    {
        if (s.AccessibilityServices.Contains(package))
            findings.Add(new(FindingSeverity.High, "Has accessibility access",
                "It can read everything on screen, including passwords as you type them, and tap for you. "
                + "Only apps you deliberately set up (e.g. a screen reader) should have it.", package));

        if (s.DeviceAdmins.Contains(package))
            findings.Add(new(FindingSeverity.High, "Is a device administrator",
                "It can lock or wipe the phone and cannot be uninstalled until its admin role is switched off in Settings.", package));

        if (s.NotificationListeners.Contains(package))
            findings.Add(new(FindingSeverity.Medium, "Reads all notifications",
                "It sees every notification, including message previews and one-time login codes.", package));

        var details = s.Packages.GetValueOrDefault(package);
        var granted = details?.Permissions.Where(p => p.Granted).Select(p => p.Name).ToHashSet() ?? [];

        if (package != s.DefaultSmsApp && MessagePermissions.Any(p => granted.Contains(AndroidPrefix + p)))
            findings.Add(new(FindingSeverity.Medium, "Can read your texts or call log",
                "It is not your messaging app, yet it can read SMS (including bank codes) or your call history. "
                + "Revoke it in the Privacy tab unless it needs this.", package));

        // Many services legitimately have no icon; one that also holds sensitive grants is how
        // stalkerware hides from the person it watches.
        if (s.LauncherPackages is { } launchable && !launchable.Contains(package)
            && details?.Permissions.Any(p => p.Granted && p.IsSensitive) == true)
            findings.Add(new(FindingSeverity.Medium, "Has no icon but holds sensitive permissions",
                "It does not appear on the home screen, so it is easy to miss, yet it can reach private data.", package));

        if (details is not null && details.Installer != PlayStore)
            findings.Add(new(FindingSeverity.Low, "Installed from outside Google Play",
                details.Installer is { } other
                    ? $"It came through {other}, not the Play Store, so Google did not review it."
                    : "It was installed from a file or a computer, so no store reviewed it.", package));
    }
}
