using System.Reflection;
using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Security;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class SpecialAccessTests
{
    // Trimmed from a Samsung A54 on Android 16, with a uid-level mode added the way `appops get`
    // prints one (first, before the package's line).
    private const string AppOpQueries = """
        @com.facebook.orca SYSTEM_ALERT_WINDOW
        SYSTEM_ALERT_WINDOW: allow; time=+4m2s20ms ago; rejectTime=+911d4h24m39s821ms ago
        @com.facebook.orca MANAGE_EXTERNAL_STORAGE
        MANAGE_EXTERNAL_STORAGE: default; rejectTime=+16h6m25s169ms ago
        @com.android.chrome REQUEST_INSTALL_PACKAGES
        Uid mode: REQUEST_INSTALL_PACKAGES: allow
        REQUEST_INSTALL_PACKAGES: ignore; time=+61d21h54m58s656ms ago
        @com.example.quiet GET_USAGE_STATS
        No operations.
        """;

    [Fact]
    public void ParseAppOpQueries_ReadsTheModeThatDecides()
    {
        var states = AndroidOutputParser.ParseAppOpQueries(AppOpQueries);

        Assert.Equal(new AppOpState("allow", false, new TimeSpan(0, 0, 4, 2, 20)), states[("com.facebook.orca", "SYSTEM_ALERT_WINDOW")]);
        Assert.Equal("default", states[("com.facebook.orca", "MANAGE_EXTERNAL_STORAGE")].Mode);
        // The uid's mode overrides the package's, but the package line still tells when it was used.
        var chrome = states[("com.android.chrome", "REQUEST_INSTALL_PACKAGES")];
        Assert.Equal(("allow", true), (chrome.Mode, chrome.IsUidMode));
        Assert.Equal(TimeSpan.FromDays(61), chrome.LastUsed!.Value - new TimeSpan(0, 21, 54, 58, 656));
        Assert.Equal(new AppOpState("default", false, null), states[("com.example.quiet", "GET_USAGE_STATS")]);
    }

    [Fact]
    public void ParseReceivers_GroupsComponentsByPackage()
    {
        const string output = """
            284 receivers found:
              Receiver #0:
                priority=2147483647 preferredOrder=0 match=0x108000 specificIndex=-1 isDefault=false
                com.android.traceur/.Receiver
              Receiver #1:
                priority=0 preferredOrder=0 match=0x108000 specificIndex=-1 isDefault=false
                com.whatsapp/.BootReceiver
              Receiver #2:
                priority=0 preferredOrder=0 match=0x108000 specificIndex=-1 isDefault=false
                com.whatsapp/com.whatsapp.push.Restarter$Receiver
            No receivers found
                com.whatsapp/.BootReceiver
            """;

        var receivers = AndroidOutputParser.ParseReceivers(output);

        Assert.Equal(["com.android.traceur", "com.whatsapp"], receivers.Keys.Order());
        Assert.Equal(["com.whatsapp/.BootReceiver", "com.whatsapp/com.whatsapp.push.Restarter$Receiver"], receivers["com.whatsapp"]);
    }

    // Records the `appops set` calls the demo phone receives.
    public class RecordingProxy : DispatchProxy
    {
        internal IDeviceService Inner { get; set; } = null!;
        internal List<(string Op, string Mode, bool ForUid)> AppOpCalls { get; } = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IDeviceService.SetAppOpAsync))
                AppOpCalls.Add(((string)args![2]!, (string)args[3]!, (bool)args[4]!));
            return method.Invoke(Inner, args);
        }
    }

    [Fact]
    public async Task Undo_puts_back_the_exact_mode_the_app_had()
    {
        var device = DispatchProxy.Create<IDeviceService, RecordingProxy>();
        var recorder = (RecordingProxy)(object)device;
        recorder.Inner = new DemoDeviceService();
        var root = Path.Combine(Path.GetTempPath(), "iconoclast-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var log = new SqliteChangeLog(Path.Combine(root, "log.db"));
            var manager = new DeviceManager(device, log, new EmbeddedPackageCatalog(), new LocalApkInspector(),
                Path.Combine(root, "removed-apps"));
            var app = new InstalledApp { PackageName = "com.android.chrome", Type = AppType.User, State = AppState.Enabled };
            var grant = new SpecialAccessGrant(app.PackageName, SpecialAccessKind.InstallApps)
            {
                AppOp = "REQUEST_INSTALL_PACKAGES",
                Mode = "default",
                IsUidMode = true
            };

            var record = await manager.DenySpecialAccessAsync("demo-pixel-7", app, grant);
            await manager.UndoAsync("demo-pixel-7", record);

            Assert.True(record.Succeeded, record.Detail);
            Assert.Equal([("REQUEST_INSTALL_PACKAGES", "ignore", true), ("REQUEST_INSTALL_PACKAGES", "default", true)], recorder.AppOpCalls);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
