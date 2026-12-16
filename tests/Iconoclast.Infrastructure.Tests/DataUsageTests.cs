using Iconoclast.Application.Network;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class DataUsageTests
{
    // Shaped like `dumpsys netstats --full --uid` on Android 8.1; the Wi-Fi name is made up.
    private const string Netstats = """
        Dev stats:
          Pending bytes: 297023
          Complete history:
          ident=[{type=WIFI, subType=COMBINED, networkId="HomeNet", metered=false}] uid=-1 set=ALL tag=0x0
            NetworkStatsHistory: bucketDuration=3600
              st=1797264000 rb=999999 rp=1 tb=999999 tp=1 op=0
        UID stats:
          Pending bytes: 1428942
          Complete history:
          ident=[{type=WIFI, subType=COMBINED, networkId="HomeNet", metered=false}] uid=10120 set=DEFAULT tag=0x0
            NetworkStatsHistory: bucketDuration=7200
              st=1000 rb=500 rp=5 tb=500 tp=5 op=0
              st=1797264000 rb=1000 rp=10 tb=200 tp=2 op=0
              st=1797271200 rb=300 rp=3 tb=100 tp=1 op=0
          ident=[{type=MOBILE, subType=COMBINED, subscriberId=123456, metered=true}] uid=10120 set=FOREGROUND tag=0x0
            NetworkStatsHistory: bucketDuration=7200
              st=1797264000 rb=4000 rp=40 tb=1000 tp=10 op=0
          ident=[{type=WIFI, subType=COMBINED, networkId="Cafe", metered=false}] uid=10120 set=DEFAULT tag=0x0
            NetworkStatsHistory: bucketDuration=7200
              st=1797264000 rb=50 rp=1 tb=50 tp=1 op=0
          ident=[{type=MOBILE, subType=COMBINED, subscriberId=123456, metered=true}] uid=-5 set=DEFAULT tag=0x0
            NetworkStatsHistory: bucketDuration=7200
              st=1797264000 rb=7000 rp=70 tb=0 tp=0 op=0
        UID tag stats:
          Complete history:
          ident=[{type=WIFI, subType=COMBINED, networkId="HomeNet", metered=false}] uid=10120 set=DEFAULT tag=0xffffff01
            NetworkStatsHistory: bucketDuration=7200
              st=1797264000 rb=88888 rp=1 tb=88888 tp=1 op=0
        """;

    private static readonly DateTimeOffset Since = DateTimeOffset.FromUnixTimeSeconds(1797000000);

    [Fact]
    public void ParseNetstatsUid_SumsBucketsPerUidNetworkAndSet_InTheWindowOnly()
    {
        var traffic = AndroidOutputParser.ParseNetstatsUid(Netstats, Since);

        // Two Wi-Fi networks for the same uid fold together; the bucket from 1970 is outside the window.
        Assert.Equal(1000 + 200 + 300 + 100 + 50 + 50,
            traffic.Single(t => t is { Uid: 10120, Network: NetworkKind.Wifi, Foreground: false }).Bytes);
        Assert.Equal(5000, traffic.Single(t => t is { Uid: 10120, Network: NetworkKind.Mobile, Foreground: true }).Bytes);
        Assert.Equal(7000, traffic.Single(t => t.Uid == DataUsage.TetheringUid).Bytes);
        // Device-wide and per-tag sections are not counted.
        Assert.Equal(3, traffic.Count);
    }

    [Theory]
    [InlineData("Restrict background blacklisted UIDs: none", new int[0])]
    [InlineData("Restrict background blacklisted UIDs: 10120 10132 \r\n", new[] { 10120, 10132 })]
    [InlineData("Restrict background denylisted UIDs: 10200", new[] { 10200 })]
    public void ParseUidList_ReadsTheNumbersAfterTheColon(string output, int[] expected)
    {
        Assert.Equal(expected.OrderBy(x => x), AndroidOutputParser.ParseUidList(output).OrderBy(x => x));
    }

    [Fact]
    public void Analyze_NamesAppsAndSystemUids_AndMarksRestrictedOnes()
    {
        var usage = new DataUsage(Since,
        [
            new UidTraffic(10120, NetworkKind.Mobile, false, 3000),
            new UidTraffic(10120, NetworkKind.Wifi, true, 1000),
            new UidTraffic(1010120, NetworkKind.Mobile, true, 500),
            new UidTraffic(1000, NetworkKind.Wifi, false, 800),
            new UidTraffic(DataUsage.TetheringUid, NetworkKind.Mobile, false, 200)
        ])
        {
            PackagesByUid = new Dictionary<int, IReadOnlyList<string>> { [10120] = ["com.example.chat"] },
            BackgroundRestricted = new HashSet<int> { 10120 }
        };
        var apps = new[] { new InstalledApp { PackageName = "com.example.chat" } };

        var report = DataUsageAnalyzer.Analyze(usage, apps);

        var chat = report.Rows[0];
        Assert.Equal("com.example.chat", chat.PackageName);
        Assert.Equal(10120, chat.Uid);
        Assert.Equal(3500, chat.MobileBytes);
        Assert.Equal(3000, chat.BackgroundMobileBytes);
        Assert.True(chat.BackgroundRestricted);
        Assert.True(chat.CanRestrict);
        Assert.Contains(report.Rows, r => r is { Name: "Android system", CanRestrict: false });
        Assert.Contains(report.Rows, r => r.Name.StartsWith("Hotspot", StringComparison.Ordinal));
        Assert.Equal(3700, report.MobileBytes);
    }

    [Fact]
    public async Task RestrictingBackgroundData_IsLoggedAndUndone()
    {
        var db = Path.Combine(Path.GetTempPath(), $"iconoclast-data-{Guid.NewGuid():N}.db");
        try
        {
            var manager = new DeviceManager(new DemoDeviceService(), new SqliteChangeLog(db),
                new EmbeddedPackageCatalog(), new LocalApkInspector());
            var apps = await manager.GetAppsAsync("demo-1");
            var app = apps.Single(a => a.PackageName == "com.facebook.katana");

            var record = await manager.SetBackgroundDataAsync("demo-1", app, restricted: true);
            Assert.True(record.Succeeded);
            Assert.Equal(ChangeAction.RestrictBackgroundData, record.Action);
            Assert.True((await manager.GetDataUseAsync("demo-1", apps)).Rows.Single(r => r.PackageName == app.PackageName).BackgroundRestricted);

            await manager.UndoAsync(record.DeviceSerial, record);
            Assert.False((await manager.GetDataUseAsync("demo-1", apps)).Rows.Single(r => r.PackageName == app.PackageName).BackgroundRestricted);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(db);
        }
    }

    // Android 16 numbers the network type (0 mobile, 1 Wi-Fi) and adds "op=" to each bucket.
    [Fact]
    public void ParseNetstatsUid_ReadsNumericNetworkTypes()
    {
        const string android16 = """
            UID stats:
              Pending bytes: 1037359
              Complete history:
              ident=[{type=0, ratType=0, subscriberId=X, metered=true, defaultNetwork=true, subId=1, transports={0}}] uid=10200 set=DEFAULT tag=0x0
                NetworkStatsHistory: bucketDuration=7200
                  st=1796184000 rb=1000 rp=2 tb=24 tp=1 op=0
              ident=[{type=1, ratType=-1, wifiNetworkKey=X, metered=false, defaultNetwork=true, transports={1}}] uid=10200 set=FOREGROUND tag=0x0
                NetworkStatsHistory: bucketDuration=7200
                  st=1796184000 rb=5000 rp=9 tb=100 tp=3 op=0
            """;

        var traffic = AndroidOutputParser.ParseNetstatsUid(android16, DateTimeOffset.FromUnixTimeSeconds(1796000000));

        Assert.Contains(traffic, t => t is { Uid: 10200, Network: NetworkKind.Mobile, Foreground: false, Bytes: 1024 });
        Assert.Contains(traffic, t => t is { Uid: 10200, Network: NetworkKind.Wifi, Foreground: true, Bytes: 5100 });
    }
}
