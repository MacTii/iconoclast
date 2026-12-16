using Iconoclast.Application.Ios;
using Iconoclast.Domain.Ios;
using Iconoclast.Infrastructure.Ios;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class IosTests
{
    private static readonly DateTime Since = new(2026, 11, 16);

    [Fact]
    public void CrashReports_AreGroupedByWhatHappenedAndNamedAfterTheApp()
    {
        // The shapes an iPhone on iOS 27 keeps in its report folder.
        string[] names =
        [
            "Messenger-2026-12-14-093012.ips.synced",
            "Messenger-2026-12-15-101500.ips",
            "ExcUserFault_TeamSpaceApp-2026-12-10-120000.123.ips.synced",
            "Instagram.diskwrites_resource-2026-12-11-080000.ips.synced",
            "logd.cpu_resource-2026-12-12-010000.ips.synced",
            "JetsamEvent-2026-12-13-220000.ips.synced",
            "JetsamEvent-2026-12-14-230000.ips.synced",
            "panic-full-2026-12-01-040000.ips",
            "SystemMemoryReset-2026-12-02-050000.ips.synced",
            "WiFiLQMMetrics-2026-12-14-120000.ips.synced",
            "Messenger-2026-10-01-120000.ips.synced",
            "DiagnosticLogs",
            "ota_patch.txt.synced",
        ];
        IosApp[] apps = [new() { Id = "com.facebook.Messenger", Name = "Messenger", Executable = "Messenger" }];

        var summary = IosCrashReports.Summarize(names, apps, Since);

        Assert.Equal(2, summary.Restarts);
        Assert.Equal(2, summary.OutOfMemory);
        var messenger = Assert.Single(summary.Groups, g => g.Process == "Messenger");
        Assert.Equal((IosReportKind.AppCrash, "Messenger", 2), (messenger.Kind, messenger.AppName, messenger.Count));
        Assert.Equal(new DateTime(2026, 12, 15, 10, 15, 0), messenger.Latest);
        Assert.Contains(summary.Groups, g => g is { Kind: IosReportKind.AppCrash, Process: "TeamSpaceApp", AppName: null });
        Assert.Contains(summary.Groups, g => g is { Kind: IosReportKind.HeavyWrites, Process: "Instagram" });
        Assert.Contains(summary.Groups, g => g is { Kind: IosReportKind.HeavyCpu, Process: "logd" });
        Assert.DoesNotContain(summary.Groups, g => g.Process == "WiFiLQMMetrics");
        Assert.Equal(IosReportKind.Restart, summary.Groups[0].Kind);
    }

    [Fact]
    public void BatteryHealth_ComparesTheCapacityItHoldsNowWithWhenNew()
    {
        // Read from an iPhone 16 with 609 cycles: Settings showed 90 %.
        var battery = new IosBattery { CycleCount = 609, DesignCapacity = 3521, NominalCapacity = 3169, RawMaxCapacity = 3220 };

        var health = IosBatteryHealth.From(battery, "iPhone17,3");

        Assert.Equal(0.90, health.MaximumCapacity!.Value, 2);
        Assert.Equal(1000, health.RatedCycles);
        Assert.False(health.NeedsService);
    }

    [Fact]
    public void BatteryHealth_RecommendsAServiceBelow80Percent()
    {
        var worn = new IosBattery { CycleCount = 812, DesignCapacity = 3279, NominalCapacity = 2510 };

        var health = IosBatteryHealth.From(worn, "iPhone14,5");

        Assert.True(health.NeedsService);
        Assert.Equal(500, health.RatedCycles);
        Assert.Contains("battery service", health.Verdict);
    }

    [Theory]
    [InlineData("iPhone17,3", "iPhone 16")]
    [InlineData("iPhone15,2", "iPhone 14 Pro")]
    [InlineData("iPhone99,1", "iPhone99,1")]
    [InlineData(null, "iPhone")]
    public void ModelNames_TranslateHardwareIdentifiers(string? productType, string expected) =>
        Assert.Equal(expected, IosModelNames.Of(productType));

    [Fact]
    public void AppTraits_DescribeWhatTheAppDeclares()
    {
        var app = new IosApp
        {
            Id = "com.example.run",
            Name = "Run",
            Usages = ["NSLocationWhenInUseUsageDescription", "NSLocationAlwaysAndWhenInUseUsageDescription", "NSMotionUsageDescription"],
            BackgroundModes = ["remote-notification", "location", "fetch"],
            Signer = "iPhone Distribution: Example Ltd"
        };

        Assert.Equal(["Location, also in background", "Motion & fitness"], IosAppTraits.CanAskFor(app));
        Assert.Equal(["Follows location in background"], IosAppTraits.InBackground(app));
        Assert.True(IosAppTraits.IsOutsideAppStore(app));
        Assert.False(IosAppTraits.IsOutsideAppStore(app with { Signer = IosAppTraits.AppStoreSigner }));
    }

    [Theory]
    [InlineData("no-driver", IosErrorKind.NoDriver)]
    [InlineData("trust-pending", IosErrorKind.TrustPending)]
    [InlineData("locked", IosErrorKind.Locked)]
    [InlineData("something-new", IosErrorKind.Failed)]
    public void BridgeErrors_MapToWhatTheUserMustDo(string error, IosErrorKind expected) =>
        Assert.Equal(expected, PyMobileDeviceService.KindOf(error));

    // Apple's installer is run as administrator only after this check, so it must reject an
    // unsigned file and a file signed by anyone else.
    [Fact]
    public void Authenticode_AcceptsOnlyAValidSignatureFromTheNamedPublisher()
    {
        if (!OperatingSystem.IsWindows())
            return;
        // The test host is Microsoft's own signed executable.
        var unsigned = Path.Combine(Path.GetTempPath(), $"iconoclast-unsigned-{Guid.NewGuid():N}.exe");
        File.Copy(typeof(IosTests).Assembly.Location, unsigned);
        try
        {
            Assert.True(Authenticode.IsSignedBy(Environment.ProcessPath!, "Microsoft Corporation"));
            Assert.False(Authenticode.IsSignedBy(Environment.ProcessPath!, "Apple Inc."));
            Assert.False(Authenticode.IsSignedBy(unsigned, "Microsoft Corporation"));
        }
        finally
        {
            File.Delete(unsigned);
        }
    }
}
