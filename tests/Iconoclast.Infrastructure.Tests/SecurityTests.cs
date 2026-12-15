using Iconoclast.Application.Security;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Security;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class SecurityTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);

    [Fact]
    public void ParseComponentList_ReadsPackagesAndTreatsNullAsEmpty()
    {
        Assert.Empty(AndroidOutputParser.ParseComponentList("null\n"));
        Assert.Equal(["com.a", "com.b.c"],
            AndroidOutputParser.ParseComponentList("com.a/.Svc:com.b.c/com.b.c.Listener").Order());
    }

    [Fact]
    public void ParseDeviceAdmins_ReadsOnlyTheEnabledSection()
    {
        var output = """
            Current Device Policy Manager state:
              Enabled Device Admins (User 0, provisioningState: 3):
                com.google.android.gms/.mdm.receivers.MdmDeviceAdminReceiver:
                  uid=10013
                  testOnlyAdmin=false
                com.evil.spy/.AdminReceiver:
                  uid=10200
              Other section:
                com.not.an.admin/.Thing:
            """;

        Assert.Equal(["com.evil.spy", "com.google.android.gms"], AndroidOutputParser.ParseDeviceAdmins(output).Order());
    }

    [Fact]
    public void ParseLauncherPackages_ReadsComponentsOrNullWhenUnsupported()
    {
        var brief = "priority=0 preferredOrder=0 match=0x108000 specificIndex=-1 isDefault=false\n  com.android.chrome/com.google.android.apps.chrome.Main\n";
        Assert.Equal(["com.android.chrome"], AndroidOutputParser.ParseLauncherPackages(brief)!);
        Assert.Null(AndroidOutputParser.ParseLauncherPackages("Unknown command: query-activities"));
    }

    [Fact]
    public void Analyze_FlagsTheStalkerwareProfileInAUserApp()
    {
        var snapshot = new SecuritySnapshot
        {
            AccessibilityServices = new HashSet<string> { "com.spy" },
            DeviceAdmins = new HashSet<string> { "com.spy" },
            LauncherPackages = new HashSet<string> { "com.ok" },
            DefaultSmsApp = "com.sms",
            Packages = new Dictionary<string, AppDetails>
            {
                ["com.spy"] = new() { Permissions = [Granted("READ_SMS", sensitive: true)] },
                ["com.ok"] = new() { Installer = "com.android.vending" }
            }
        };

        var findings = SecurityAnalyzer.Analyze(snapshot, [App("com.spy"), App("com.ok")], Today);
        var spy = findings.Where(f => f.PackageName == "com.spy").Select(f => f.Title).ToList();

        Assert.Contains("Has accessibility access", spy);
        Assert.Contains("Is a device administrator", spy);
        Assert.Contains("Can read your texts or call log", spy);
        Assert.Contains("Has no icon but holds sensitive permissions", spy);
        Assert.Contains("Installed from outside Google Play", spy);
        Assert.DoesNotContain(findings, f => f.PackageName == "com.ok");
        Assert.Equal(FindingSeverity.High, findings[0].Severity);
    }

    [Fact]
    public void Analyze_TrustsSystemAppsAndTheDefaultSmsApp()
    {
        var snapshot = new SecuritySnapshot
        {
            AccessibilityServices = new HashSet<string> { "com.system" },
            DefaultSmsApp = "com.sms",
            Packages = new Dictionary<string, AppDetails>
            {
                ["com.sms"] = new() { Installer = "com.android.vending", Permissions = [Granted("READ_SMS", sensitive: true)] }
            }
        };

        var findings = SecurityAnalyzer.Analyze(snapshot, [App("com.system", AppType.System), App("com.sms")], Today);

        Assert.DoesNotContain(findings, f => f.PackageName is not null);
    }

    [Theory]
    [InlineData("2026-03-05", null)]
    [InlineData("2025-11-01", FindingSeverity.Medium)]
    [InlineData("2019-03-01", FindingSeverity.High)]
    public void Analyze_RatesTheSecurityPatchByAge(string patch, FindingSeverity? expected)
    {
        var findings = SecurityAnalyzer.Analyze(new SecuritySnapshot { SecurityPatch = patch }, [], Today);

        var finding = findings.FirstOrDefault(f => f.Title.StartsWith("No security updates", StringComparison.Ordinal));
        Assert.Equal(expected, finding?.Severity);
    }

    private static InstalledApp App(string package, AppType type = AppType.User) =>
        new() { PackageName = package, Type = type, State = AppState.Enabled };

    private static AppPermission Granted(string shortName, bool sensitive) =>
        new("android.permission." + shortName, Granted: true, IsSensitive: sensitive, IsRuntime: true);
}
