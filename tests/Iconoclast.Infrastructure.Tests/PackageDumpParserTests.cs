using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class PackageDumpParserTests
{
    // Trimmed from Android 8.1 output; the "Permissions:" and "Package Changes:" sections around
    // "Packages:" must not leak into the result.
    private const string Dump = """
        Permissions:
          Permission [com.example.app.PRIVATE] (906a774):
            perm=Permission{692d49d com.example.app.PRIVATE}
        Packages:
          Package [com.example.app] (2d1e0b3):
            versionCode=699503721 minSdk=26 targetSdk=35
            versionName=8.22.46-release
            firstInstallTime=2024-12-05 07:31:24
            lastUpdateTime=2025-01-10 18:02:00
            installerPackageName=com.android.vending
            requested permissions:
              android.permission.INTERNET
              android.permission.RECORD_AUDIO
              android.permission.CAMERA
              android.permission.WRITE_EXTERNAL_STORAGE: restricted=true
            install permissions:
              android.permission.INTERNET: granted=true
            User 0: ceDataInode=123 installed=true hidden=false enabled=1
              runtime permissions:
                android.permission.RECORD_AUDIO: granted=true
                android.permission.CAMERA: granted=false, flags=[ USER_SET ]
              enabledComponents:
                com.example.app.Receiver

        Package Changes:
          Sequence number=29
          User 0:
            seq=11, package=com.other.app
        """;

    [Fact]
    public void Parse_ReadsVersionAndInstallInfo()
    {
        var details = PackageDumpParser.Parse(Dump);

        Assert.Equal("8.22.46-release", details.VersionName);
        Assert.Equal(699503721, details.VersionCode);
        Assert.Equal(26, details.MinSdk);
        Assert.Equal(35, details.TargetSdk);
        Assert.Equal(new DateTime(2024, 12, 5, 7, 31, 24), details.FirstInstalled);
        Assert.Equal(new DateTime(2025, 1, 10, 18, 2, 0), details.LastUpdated);
        Assert.Equal("com.android.vending", details.Installer);
    }

    [Fact]
    public void Parse_MergesRequestedWithGrantState()
    {
        var permissions = PackageDumpParser.Parse(Dump).Permissions.ToDictionary(p => p.ShortName);

        Assert.Equal(4, permissions.Count);
        Assert.True(permissions["INTERNET"].Granted);
        Assert.True(permissions["RECORD_AUDIO"].Granted);
        Assert.False(permissions["CAMERA"].Granted);
        Assert.False(permissions["WRITE_EXTERNAL_STORAGE"].Granted); // requested, never granted
    }

    [Fact]
    public void Parse_FlagsSensitivePermissionsAndListsThemFirst()
    {
        var permissions = PackageDumpParser.Parse(Dump).Permissions;

        Assert.False(permissions.Single(p => p.ShortName == "INTERNET").IsSensitive);
        Assert.True(permissions.Single(p => p.ShortName == "CAMERA").IsSensitive);
        Assert.Equal("INTERNET", permissions[^1].ShortName);
        Assert.Equal("RECORD_AUDIO", permissions[0].ShortName); // sensitive and granted
    }

    [Fact]
    public void Parse_OnlyRuntimePermissionsAreRevocable()
    {
        var permissions = PackageDumpParser.Parse(Dump).Permissions.ToDictionary(p => p.ShortName);

        Assert.True(permissions["RECORD_AUDIO"].IsRuntime);          // in the runtime list
        Assert.True(permissions["WRITE_EXTERNAL_STORAGE"].IsRuntime); // dangerous, never asked
        Assert.False(permissions["INTERNET"].IsRuntime);             // install-time
    }

    [Fact]
    public void Parse_SystemAppWithoutInstaller()
    {
        var details = PackageDumpParser.Parse("Packages:\n  Package [android] (1):\n    installerPackageName=null\n");

        Assert.Null(details.Installer);
        Assert.Empty(details.Permissions);
    }

    [Fact]
    public void ParseAll_SplitsEveryPackageAndIgnoresHiddenOnes()
    {
        var output = """
            Packages:
              Package [com.a] (1):
                versionName=1.0
                requested permissions:
                  android.permission.CAMERA
                User 0: installed=true
                  runtime permissions:
                    android.permission.CAMERA: granted=true
              Package [com.b] (2):
                versionName=2.0
                install permissions:
                  android.permission.INTERNET: granted=true
            Hidden system packages:
              Package [com.a] (3):
                versionName=0.9
            """;

        var all = PackageDumpParser.ParseAll(output);

        Assert.Equal(2, all.Count);
        Assert.Equal("1.0", all["com.a"].VersionName); // not the hidden 0.9 copy
        Assert.True(all["com.a"].Permissions.Single().Granted);
        Assert.Equal("INTERNET", all["com.b"].Permissions.Single().ShortName);
    }

    [Fact]
    public void ParseDiskStats_JoinsTheParallelArrays()
    {
        var output = """
            App Size: 1972453376
            Package Names: ["com.a","com.b"]
            App Sizes: [4096,8192]
            App Data Sizes: [73728,15175680]
            Cache Sizes: [16384,45056]
            """;

        var stats = AndroidOutputParser.ParseDiskStats(output);

        Assert.Equal((73728L, 16384L), stats["com.a"]);
        Assert.Equal((15175680L, 45056L), stats["com.b"]);
    }

    [Fact]
    public void ParseDiskStats_MismatchedArraysYieldNothing()
    {
        var stats = AndroidOutputParser.ParseDiskStats("Package Names: [\"com.a\"]\nApp Data Sizes: [1,2]\nCache Sizes: [1]");

        Assert.Empty(stats);
    }

    [Fact]
    public void ParseMemInfoTotalKb_ReadsPssOrNullWhenNotRunning()
    {
        var running = """
            ** MEMINFO in pid 21726 [com.google.android.gms] **
                             Total    Dirty    Clean
                    TOTAL    60550    18796    18380
                   TOTAL:    60550       TOTAL SWAP PSS:    10550
            """;

        Assert.Equal(60550, AndroidOutputParser.ParseMemInfoTotalKb(running));
        Assert.Null(AndroidOutputParser.ParseMemInfoTotalKb("No process found for: com.x"));
    }

    [Fact]
    public void ParsePmPath_ListsBaseThenSplits()
    {
        var paths = AndroidOutputParser.ParsePmPath(
            "package:/data/app/x/base.apk\npackage:/data/app/x/split_config.xxhdpi.apk\n");

        Assert.Equal(["/data/app/x/base.apk", "/data/app/x/split_config.xxhdpi.apk"], paths);
    }

    [Fact]
    public void ParseDisabledUntilUsed_TiesEachStateLineToThePackageAboveIt()
    {
        const string output = """
              Package [com.example.sleeping] (16a5e21):
                User 0: ceDataInode=1 installed=true hidden=false stopped=true enabled=4 instant=false
              Package [com.example.awake] (55bca21):
              Package [com.example.also.sleeping] (fede1a3):
                User 0: ceDataInode=2 installed=true hidden=false stopped=true enabled=4 instant=false
            """;

        Assert.Equal(["com.example.also.sleeping", "com.example.sleeping"],
            AndroidOutputParser.ParseDisabledUntilUsed(output).Order());
    }

    [Theory]
    [InlineData("com.example.app", "com.android.vending")]
    [InlineData("com.example.app.beta", null)]
    [InlineData("com.example", null)]
    public void ParseInstaller_PicksTheExactPackage(string package, string? expected)
    {
        const string output = "package:com.example.app  installer=com.android.vending\n" +
                              "package:com.example.app.beta  installer=null\n";

        Assert.Equal(expected, AndroidOutputParser.ParseInstaller(output, package));
    }
}
