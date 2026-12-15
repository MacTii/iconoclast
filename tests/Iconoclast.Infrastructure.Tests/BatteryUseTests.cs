using Iconoclast.Application.Battery;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;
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
