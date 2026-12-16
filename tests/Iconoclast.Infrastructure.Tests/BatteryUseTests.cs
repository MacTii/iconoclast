using Iconoclast.Application.Battery;
using Iconoclast.Domain.Applications;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class BatteryUseTests
{
    // Trimmed from an LG K10 on Android 8.1, plus a line in the Android 10+ "UID … fg: bg:" form.
    private const string BatteryStats = """
        Statistics since last charge:
          System starts: 0, currently on battery: true
          Time on battery: 2h 4m 4s 540ms (0,3%) realtime, 4s 539ms (100,0%) uptime
          Time on battery screen off: 1h 30m 0ms (0,0%) realtime, 0ms (0,0%) uptime
          Time on battery screen doze: 0ms (0,0%)

          Estimated power use (mAh):
            Capacity: 2800, Computed drain: 41.5, actual drain: 0
            Screen: 20.1 Excluded from smearing
            Uid u0a173: 12.3 ( cpu=4.1 wake=8.2 ) Including smearing: 13.0 ( proportional=0.7 )
            UID u10a5: 3.5 fg: 2.0 bg: 1.5 ( cpu=3.5 )
            Uid 1000: 0.00000252 ( sensor=0.00000252 ) Excluded from smearing
            Unaccounted: 5.6

          0:
            Proc touch_boost:
              CPU: 0ms usr + 90ms krn ; 0ms fg
        """;

    [Fact]
    public void ParseBatteryStats_ReadsTimesTotalsAndConsumers()
    {
        var usage = AndroidOutputParser.ParseBatteryStats(BatteryStats);

        Assert.Equal(new TimeSpan(0, 2, 4, 4, 540), usage.OnBattery);
        Assert.Equal(TimeSpan.FromMinutes(90), usage.ScreenOffOnBattery);
        Assert.Equal((2800, 41.5), (usage.CapacityMah!.Value, usage.ComputedDrainMah!.Value));
        Assert.Equal(["Screen", "Uid u0a173", "UID u10a5", "Uid 1000", "Unaccounted"], usage.Consumers.Select(c => c.Name));

        var app = usage.Consumers[1];
        Assert.Equal((10173, 12.3), (app.Uid!.Value, app.MilliampHours));
        Assert.Equal(8.2, app.Breakdown["wake"]);
        Assert.Equal(1_010_005, usage.Consumers[2].Uid);
    }

    // Shape of a Samsung A54 on Android 16, numbers made up.
    private const string BatteryStatsAndroid16 = """
          Estimated power use (mAh):
            Capacity: 5000, Rated: 4905, Typical: 5000, Computed drain: 900, actual drain: 900
            Global
            screen: 300 apps: 300
            cpu: 400 apps: 390 duration: 6h 4m 23s 5ms
            phone: 125 apps: 0
              (on battery, screen on)
              screen: 300 apps: 300
              cpu: 250 apps: 245 duration: 3h 0m 0s 0ms
            (not on battery, screen off/doze)
            cpu: 50 apps: 50 duration: 1h 0m 0s 0ms
        UID u0a513: 690 fg: 483 (3h 39m 14s 165ms) bg: 207 (6m 52s 228ms)
            screen=300 cpu=390 cpu:fg=169 wakelock=12.5 (2h 3m 1s 506ms)
            (on battery, screen on) screen=300 cpu=200

        Proc touch_boost:
        """;

    [Fact]
    public void ParseBatteryStats_Android16_CountsOnlyTotalsAndTheHardwareShareNotInApps()
    {
        var usage = AndroidOutputParser.ParseBatteryStats(BatteryStatsAndroid16);

        Assert.Equal((5000, 900.0), (usage.CapacityMah!.Value, usage.ComputedDrainMah!.Value));
        Assert.Equal(["cpu", "phone", "UID u0a513"], usage.Consumers.Select(c => c.Name));
        Assert.Equal([10.0, 125.0, 690.0], usage.Consumers.Select(c => c.MilliampHours));
        Assert.Equal(new Dictionary<string, double> { ["screen"] = 300, ["cpu"] = 390, ["wakelock"] = 12.5 },
            usage.Consumers[2].Breakdown);
    }

    [Fact]
    public void Analyze_GivesAndroid16HardwareReadableNames()
    {
        var usage = AndroidOutputParser.ParseBatteryStats(BatteryStatsAndroid16);

        var report = BatteryAnalyzer.Analyze(usage, []);

        var names = report.Rows.Select(r => r.Name).ToList();
        Assert.Contains("Phone calls", names);
        Assert.Contains("Processor", names);
        Assert.DoesNotContain("cpu", names);
    }

    [Theory]
    [InlineData("1000", 1000)]
    [InlineData("u0a173", 10173)]
    [InlineData("u0i5", 99005)]
    [InlineData("nonsense", null)]
    public void ParseUid_DecodesAndroidUidNames(string token, int? expected)
    {
        Assert.Equal(expected, AndroidOutputParser.ParseUid(token));
    }

    [Fact]
    public void ParsePackageUidsAndExemptions()
    {
        var uids = AndroidOutputParser.ParsePackageUids("package:com.a uid:10173\npackage:com.b uid:1000\npackage:com.c uid:1000\n");
        Assert.Equal(["com.b", "com.c"], uids[1000]);

        var exempt = AndroidOutputParser.ParseUserDozeExemptions("system,com.google.android.gms,10120\nuser,com.spy,10200\n");
        Assert.Equal(["com.spy"], exempt);
    }

    [Fact]
    public void Analyze_NamesAppsFlagsWakeLocksAndListsExemptions()
    {
        var usage = AndroidOutputParser.ParseBatteryStats(BatteryStats) with
        {
            PackagesByUid = new Dictionary<int, IReadOnlyList<string>> { [10173] = ["com.drainer"], [10005] = ["com.chat"] },
            UserDozeExemptions = new HashSet<string> { "com.drainer", "com.idle" }
        };
        InstalledApp[] apps =
        [
            new() { PackageName = "com.drainer", Type = AppType.User, State = AppState.Enabled },
            new() { PackageName = "com.chat", Type = AppType.User, State = AppState.Enabled }
        ];

        var report = BatteryAnalyzer.Analyze(usage, apps);

        Assert.Equal(["Screen", "com.drainer", "com.chat", "Android system", "com.idle"], report.Rows.Select(r => r.Name));
        var drainer = report.Rows[1];
        Assert.Contains("Keeps the phone awake in the background", drainer.Notes);
        Assert.Contains(drainer.Notes, n => n.StartsWith("Exempt from battery optimization", StringComparison.Ordinal));
        Assert.Equal(0, report.Rows[^1].MilliampHours);
        Assert.True(report.HasEnoughData);
    }
}
