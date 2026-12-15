using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Diagnostics;

// NoUseOnRecord: Android never recorded the app in use, so Unused is how long it has been installed,
// or TimeSpan.MaxValue when the install date is unknown.
public sealed record UnusedApp(InstalledApp App, TimeSpan Unused, bool NoUseOnRecord = false)
{
    public bool InstallDateKnown => Unused != TimeSpan.MaxValue;
}

// Apps the user can open but has not for a month: candidates to disable or remove.
public static class UnusedAppsAnalyzer
{
    public static readonly TimeSpan Threshold = TimeSpan.FromDays(30);

    // Preinstalled apps often carry a placeholder install date such as 2009-01-01 (Samsung); Android
    // came out at the end of 2008, so any date before 2010 says nothing about this phone.
    private static readonly DateTime EarliestRealInstall = new(2010, 1, 1);

    public static IReadOnlyList<UnusedApp> Find(AppActivity activity, IEnumerable<InstalledApp> apps, DateTime now)
    {
        var unused = new List<UnusedApp>();
        foreach (var app in apps)
        {
            if (app.State != AppState.Enabled || !IsWorthOffering(app, activity) ||
                !activity.SinceLastUse.TryGetValue(app.PackageName, out var recorded))
                continue;

            TimeSpan? age = activity.FirstInstalled.TryGetValue(app.PackageName, out var installed) && installed >= EarliestRealInstall
                ? now - installed
                : null;
            if (age < Threshold)
                continue;

            if (recorded is not { } since)
            {
                unused.Add(new UnusedApp(app, age ?? TimeSpan.MaxValue, NoUseOnRecord: true));
                continue;
            }

            // Older Android reports an app it never saw in use as the whole time it has kept records,
            // which can predate this install; nobody can have ignored an app for longer than it was there.
            if (age is { } ageValue && since > ageValue)
                since = ageValue;
            if (since >= Threshold)
                unused.Add(new UnusedApp(app, since));
        }
        return unused.OrderByDescending(u => u.Unused).ThenBy(u => u.App.PackageName, StringComparer.Ordinal).ToList();
    }

    private static bool IsWorthOffering(InstalledApp app, AppActivity activity)
    {
        // Services and providers are never opened by anyone, so only drawer apps say something.
        var openable = activity.Launchable is { } launchable ? launchable.Contains(app.PackageName) : app.Type == AppType.User;
        // An unused Phone or Settings app still has to stay; system apps only when the catalog lets them go.
        return openable && (app.Type == AppType.User || app.Risk is RiskLevel.Recommended or RiskLevel.Advanced);
    }
}
