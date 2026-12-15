using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Application.Diagnostics;

public sealed record UnusedApp(InstalledApp App, TimeSpan Unused);

// Apps the user can open but has not for a month: candidates to disable or remove.
public static class UnusedAppsAnalyzer
{
    public static readonly TimeSpan Threshold = TimeSpan.FromDays(30);

    public static IReadOnlyList<UnusedApp> Find(AppActivity activity, IEnumerable<InstalledApp> apps, DateTime now)
    {
        var unused = new List<UnusedApp>();
        foreach (var app in apps)
        {
            if (app.State != AppState.Enabled || !IsWorthOffering(app, activity) ||
                !activity.SinceLastUse.TryGetValue(app.PackageName, out var since))
                continue;

            // An app Android never saw in use reports the whole time it has kept records, which can
            // predate this install; nobody can have ignored an app for longer than it was there.
            if (activity.FirstInstalled.TryGetValue(app.PackageName, out var installed))
            {
                var age = now - installed;
                if (age < Threshold)
                    continue;
                if (since > age)
                    since = age;
            }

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
