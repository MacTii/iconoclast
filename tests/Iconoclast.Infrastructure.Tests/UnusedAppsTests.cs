using Iconoclast.Application.Diagnostics;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class UnusedAppsTests
{
    // Shaped like `dumpsys usagestats` on Android 8.1: the yearly stats above also say "package=",
    // but only the idle section has the time since last use.
    private const string Android8 = """
          In-memory yearly stats
            packages
              package=com.lge.camera totalTime="00:25" lastTime="14.12.2026, 09:28"
          Package idle stats:
            package=com.lge.fmradio lastUsedElapsed=+237d14h2m1s5ms lastUsedScreenOn=+9d1h0m0s0ms idle=y
            package=com.google.android.youtube lastUsedElapsed=+15d1h41m30s552ms lastUsedScreenOn=+4h7m14s439ms idle=n
              config=pl-rPL-ldltr-sw320dp-port totalTime="00:02" lastTime="14.12.2026, 17:01" count=1
        """;

    // Shaped like Android 16 on a Samsung: its own section title, "used=" and the stricter
    // "usedByUser=", and "<uninitialized>" for apps never seen in use.
    private const string Android16 = """
        User 0 App Standby States:
          package=com.example.notes u=0 bucket=40 reason=t used=+2h3m usedByUser=+40d5h usedScr=+1084d9h lastJob=-24855d
          package=com.example.radio u=0 bucket=10 reason=d used=+3d usedByUser=never usedScr=+1d lastPred=<uninitialized>
          package=com.example.lang u=0 bucket=10 reason=d used=<uninitialized> usedByUser=<uninitialized> usedScr=<uninitialized>
          package=com.example.notes u=10 bucket=10 reason=d used=+1m usedByUser=+1m
        """;

    [Fact]
    public void Reads_time_since_last_use_from_the_idle_section_only()
    {
        var idle = AndroidOutputParser.ParseAppIdle(Android8);

        Assert.Equal(2, idle.Count);
        Assert.Equal(TimeSpan.FromDays(237) + new TimeSpan(0, 14, 2, 1, 5), idle["com.lge.fmradio"]);
        Assert.False(idle.ContainsKey("com.lge.camera"));
    }

    [Fact]
    public void Prefers_use_by_the_user_and_the_first_user_profile()
    {
        var idle = AndroidOutputParser.ParseAppIdle(Android16);

        Assert.Equal(TimeSpan.FromDays(40) + TimeSpan.FromHours(5), idle["com.example.notes"]);
        // "never" carries no duration, so the broader "used" stands in.
        Assert.Equal(TimeSpan.FromDays(3), idle["com.example.radio"]);
        Assert.True(idle.ContainsKey("com.example.lang"));
        Assert.Null(idle["com.example.lang"]);
    }

    private static readonly DateTime Now = new(2026, 12, 15, 12, 0, 0);

    private static InstalledApp App(string package, AppType type = AppType.User, RiskLevel risk = RiskLevel.Unknown,
        AppState state = AppState.Enabled) => new() { PackageName = package, Type = type, Risk = risk, State = state };

    [Fact]
    public void Lists_openable_apps_left_alone_for_a_month_longest_first()
    {
        var activity = new AppActivity(new Dictionary<string, TimeSpan?>
        {
            ["a.notes"] = TimeSpan.FromDays(45),
            ["a.radio"] = TimeSpan.FromDays(400),
            ["a.chat"] = TimeSpan.FromDays(2),
            ["a.service"] = TimeSpan.FromDays(900),
            ["a.off"] = TimeSpan.FromDays(300),
            ["sys.bloat"] = TimeSpan.FromDays(500),
            ["sys.dialer"] = TimeSpan.FromDays(500),
        })
        {
            Launchable = new HashSet<string> { "a.notes", "a.radio", "a.chat", "a.off", "sys.bloat", "sys.dialer" }
        };
        InstalledApp[] apps =
        [
            App("a.notes"), App("a.radio"), App("a.chat"), App("a.service"),
            App("a.off", state: AppState.Disabled),
            App("sys.bloat", AppType.System, RiskLevel.Recommended),
            App("sys.dialer", AppType.System, RiskLevel.Unsafe),
        ];

        var unused = UnusedAppsAnalyzer.Find(activity, apps, Now);

        Assert.Equal(["sys.bloat", "a.radio", "a.notes"], unused.Select(u => u.App.PackageName));
    }

    [Fact]
    public void Never_claims_an_app_was_unused_for_longer_than_it_was_installed()
    {
        var activity = new AppActivity(new Dictionary<string, TimeSpan?>
        {
            ["a.old"] = TimeSpan.FromDays(2000),
            ["a.new"] = TimeSpan.FromDays(2000),
        })
        {
            FirstInstalled = new Dictionary<string, DateTime>
            {
                ["a.old"] = Now.AddDays(-90),
                ["a.new"] = Now.AddDays(-10),
            }
        };

        var unused = Assert.Single(UnusedAppsAnalyzer.Find(activity, [App("a.old"), App("a.new")], Now));

        Assert.Equal("a.old", unused.App.PackageName);
        Assert.Equal(TimeSpan.FromDays(90), unused.Unused);
    }

    [Fact]
    public void An_app_with_no_use_on_record_counts_from_its_install_once_it_is_a_month_old()
    {
        var activity = new AppActivity(new Dictionary<string, TimeSpan?> { ["a.old"] = null, ["a.new"] = null, ["a.undated"] = null })
        {
            FirstInstalled = new Dictionary<string, DateTime> { ["a.old"] = Now.AddDays(-400), ["a.new"] = Now.AddDays(-5) }
        };

        var unused = UnusedAppsAnalyzer.Find(activity, [App("a.old"), App("a.new"), App("a.undated")], Now);

        // Too new to judge is left out; without a date the app is still listed, just without a duration.
        Assert.Equal(["a.undated", "a.old"], unused.Select(u => u.App.PackageName));
        Assert.Equal(TimeSpan.FromDays(400), unused[1].Unused);
        Assert.All(unused, u => Assert.True(u.NoUseOnRecord));
        Assert.False(unused[0].InstallDateKnown);
    }

    [Fact]
    public void A_placeholder_install_date_is_ignored_rather_than_reported_as_years_of_disuse()
    {
        var activity = new AppActivity(new Dictionary<string, TimeSpan?> { ["sys.watch"] = null, ["sys.notes"] = TimeSpan.FromDays(50) })
        {
            FirstInstalled = new Dictionary<string, DateTime> { ["sys.watch"] = new(2009, 1, 1), ["sys.notes"] = new(2009, 1, 1) },
            Launchable = new HashSet<string> { "sys.watch", "sys.notes" }
        };
        InstalledApp[] apps = [App("sys.watch", AppType.System, RiskLevel.Recommended), App("sys.notes", AppType.System, RiskLevel.Recommended)];

        var unused = UnusedAppsAnalyzer.Find(activity, apps, Now);

        var watch = unused.Single(u => u.App.PackageName == "sys.watch");
        Assert.True(watch.NoUseOnRecord);
        Assert.False(watch.InstallDateKnown);
        Assert.Equal(TimeSpan.FromDays(50), unused.Single(u => u.App.PackageName == "sys.notes").Unused);
    }
}
