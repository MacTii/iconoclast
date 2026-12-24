using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class AndroidOutputParserTests
{
    [Fact]
    public void ParseDf_ReadsAndroid4Layout()
    {
        var report = AndroidOutputParser.ParseDf(
            "Filesystem               Size     Used     Free   Blksize\r\n/data                    2.0G     1.5G   512.0M   4096\r\n");

        Assert.Equal(2L << 30, report.TotalBytes);
        Assert.Equal(512L << 20, report.FreeBytes);
    }

    [Theory]
    [InlineData("MemTotal: 1000 kB\nMemFree: 100 kB\nBuffers: 50 kB\nCached: 150 kB\nSwapCached: 900 kB", 300L * 1024)]
    [InlineData("MemTotal: 1000 kB\nMemFree: 100 kB\nMemAvailable: 400 kB\nCached: 150 kB", 400L * 1024)]
    [InlineData("MemTotal: 433608 kB\nMemFree: 1293888 kB\nCached: 49712 kB", null)]
    public void ParseMemInfo_EstimatesAvailableMemoryOnlyWhenPlausible(string output, long? available) =>
        Assert.Equal(available, AndroidOutputParser.ParseMemInfo(output).AvailableBytes);

    [Fact]
    public void ParseToolbox_ReadsNamesAndSizes()
    {
        const string output = "drwxrwx--- root     sdcard_r          2026-12-24 15:41 My Photos\r\n"
            + "-rw-rw---- root     sdcard_r     1234 2015-07-01 14:05 a -b.txt\r\n"
            + "lrwxrwxrwx root     root              1970-04-29 09:09 etc -> /system/etc\r\n";

        Assert.Equal([("My Photos", true), ("a -b.txt", false), ("etc", false)], AndroidOutputParser.ParseToolboxNames(output));
        Assert.Equal([("/x/a -b.txt", 1234L)], AndroidOutputParser.ParseToolboxSizes(output, ["/x/a -b.txt"]));
        Assert.Empty(AndroidOutputParser.ParseToolboxSizes(output, ["/x/a -b.txt", "/x/gone.txt"]));
    }

    [Fact]
    public void ParseToolboxListing_ReadsFilesPerFolderInThePhonesTimeZone()
    {
        const string output = "Europe/Warsaw\r\n\r\n/sdcard/DCIM/:\r\ndrwxrwx--- root     sdcard_r          2026-12-24 15:41 100ANDRO\r\n"
            + "\r\n/sdcard/DCIM//100ANDRO:\r\n-rw-rw---- root     sdcard_r   123456 2015-07-01 14:05 DSC 0001.JPG\r\n";

        var file = Assert.Single(AndroidOutputParser.ParseToolboxListing(output, "/sdcard/DCIM"));

        Assert.Equal("/sdcard/DCIM/100ANDRO/DSC 0001.JPG", file.Path);
        Assert.Equal(123456, file.Bytes);
        Assert.Equal(new DateTimeOffset(2015, 7, 1, 12, 5, 0, TimeSpan.Zero), file.Modified);
    }

    [Fact]
    public void ParsePackageNames_ReadsPlainAndPathForms()
    {
        var output = """
            package:com.android.chrome
            package:/data/app/~~abc==/com.spotify.music-xyz==/base.apk=com.spotify.music
            """;

        var names = AndroidOutputParser.ParsePackageNames(output);

        Assert.Contains("com.android.chrome", names);
        Assert.Contains("com.spotify.music", names);
        Assert.Equal(2, names.Count);
    }

    [Theory]
    [InlineData("Performing Streamed Install\nSuccess", null)]
    [InlineData("Performing Streamed Install\nadb: failed to install a.apk: Failure [INSTALL_FAILED_VERSION_DOWNGRADE]",
        "INSTALL_FAILED_VERSION_DOWNGRADE")]
    [InlineData("Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Package x signatures do not match]",
        "INSTALL_FAILED_UPDATE_INCOMPATIBLE: Package x signatures do not match")]
    [InlineData("adb: failed to stat a.apk: No such file or directory", "adb: failed to stat a.apk: No such file or directory")]
    [InlineData("", "adb gave no answer.")]
    public void ParseInstallFailure_ReadsTheReasonOrNullOnSuccess(string output, string? expected)
    {
        Assert.Equal(expected, AndroidOutputParser.ParseInstallFailure(output));
    }

    [Fact]
    public void ParseWlanIp_ReadsIpDashOFormat()
    {
        var output = "23: wlan0    inet 192.168.1.23/24 brd 192.168.1.255 scope global wlan0";

        Assert.Equal("192.168.1.23", AndroidOutputParser.ParseWlanIp(output));
    }

    [Fact]
    public void ParseWlanIp_ReadsIfconfigAddrForm()
    {
        var output = "wlan0     Link encap:Ethernet\n          inet addr:10.0.0.42  Bcast:10.0.0.255  Mask:255.255.255.0";

        Assert.Equal("10.0.0.42", AndroidOutputParser.ParseWlanIp(output));
    }

    [Fact]
    public void ParseWlanIp_SkipsLoopbackAndReturnsNullWhenAbsent()
    {
        Assert.Null(AndroidOutputParser.ParseWlanIp("1: lo    inet 127.0.0.1/8 scope host lo"));
    }

    [Fact]
    public void ParsePackagePaths_MapsPackageToApkPath()
    {
        var output = "package:/system/app/Chrome/Chrome.apk=com.android.chrome";

        var paths = AndroidOutputParser.ParsePackagePaths(output);

        Assert.Equal("/system/app/Chrome/Chrome.apk", paths["com.android.chrome"]);
    }

    [Fact]
    public void ParsePackagePaths_IgnoresLinesWithoutPackage()
    {
        var output = "package:com.foo\npackage:/a/base.apk=com.bar";

        var paths = AndroidOutputParser.ParsePackagePaths(output);

        Assert.False(paths.ContainsKey("com.foo")); // no path => skipped
        Assert.True(paths.ContainsKey("com.bar"));
    }

    [Fact]
    public void ParsePackagePaths_SkipsPackagesWithoutApk()
    {
        var output = "package:null=com.facebook.katana\npackage:/a/base.apk=com.bar";

        var paths = AndroidOutputParser.ParsePackagePaths(output);

        Assert.False(paths.ContainsKey("com.facebook.katana"));
        Assert.True(paths.ContainsKey("com.bar"));
    }

    [Fact]
    public void ParseGetProp_ReadsBracketedKeyValues()
    {
        var output = """
            [ro.product.manufacturer]: [Google]
            [ro.product.model]: [Pixel 7]
            [ro.build.version.sdk]: [34]
            """;

        var props = AndroidOutputParser.ParseGetProp(output);

        Assert.Equal("Google", props["ro.product.manufacturer"]);
        Assert.Equal("Pixel 7", props["ro.product.model"]);
        Assert.Equal("34", props["ro.build.version.sdk"]);
    }

    [Fact]
    public void ParseBattery_ReadsLevelTemperatureAndMappedCodes()
    {
        var output = """
            Current Battery Service state:
              status: 3
              health: 2
              level: 83
              scale: 100
              voltage: 4187
              temperature: 298
              technology: Li-ion
            """;

        var report = AndroidOutputParser.ParseBattery(output);

        Assert.Equal(83, report.LevelPercent);
        Assert.Equal(298, report.TemperatureDeciCelsius);
        Assert.Equal(29.8, report.TemperatureCelsius);
        Assert.Equal(4187, report.VoltageMilliVolts);
        Assert.Equal("Discharging", report.Status);
        Assert.Equal("Good", report.Health);
        Assert.Equal("Li-ion", report.Technology);
    }

    [Fact]
    public void ParseLsNames_SplitsDirectoriesFromFilesAndSkipsNoise()
    {
        var output = "./\n../\nDCIM/\nDownload/\nbackup.zip\nnotes.txt\nls: ./secret: Permission denied";

        var items = AndroidOutputParser.ParseLsNames(output);

        Assert.Equal(4, items.Count);
        Assert.Contains(items, i => i.Name == "DCIM" && i.IsDirectory);
        Assert.Contains(items, i => i.Name == "backup.zip" && !i.IsDirectory);
        Assert.DoesNotContain(items, i => i.Name is "." or "..");
        Assert.DoesNotContain(items, i => i.Name.Contains("Permission"));
    }

    [Fact]
    public void Catalog_LoadsUadDatabaseAndAppliesCuratedOverrides()
    {
        var catalog = new Iconoclast.Infrastructure.Catalog.EmbeddedPackageCatalog();

        // Imported from the UAD-ng database.
        Assert.True(catalog.TryGet("org.lineageos.jelly", out var jelly));
        Assert.Equal(Iconoclast.Domain.Applications.RiskLevel.Recommended, jelly!.Risk);

        // Curated override keeps our friendlier wording.
        Assert.True(catalog.TryGet("com.facebook.katana", out var fb));
        Assert.Contains("preinstalled", fb!.Description);

        Assert.False(catalog.TryGet("com.example.not.a.real.package", out _));
    }

    [Fact]
    public void ParseStatSizes_ReadsSizeAndPathAndSkipsErrors()
    {
        var output = "36864|/data/app/com.a/base.apk\n9437184|/data/app/com.b/base.apk\nstat: '/x': No such file";

        var sizes = AndroidOutputParser.ParseStatSizes(output).ToDictionary(p => p.Path, p => p.Size);

        Assert.Equal(2, sizes.Count);
        Assert.Equal(36864L, sizes["/data/app/com.a/base.apk"]);
        Assert.Equal(9437184L, sizes["/data/app/com.b/base.apk"]);
    }

    [Fact]
    public void ParseMemInfo_ReadsTotalAndAvailableInBytes()
    {
        var output = """
            MemTotal:       11408716 kB
            MemFree:         1234567 kB
            MemAvailable:    5003264 kB
            Buffers:           12345 kB
            """;

        var report = AndroidOutputParser.ParseMemInfo(output);

        Assert.Equal(11408716L * 1024, report.TotalBytes);
        Assert.Equal(5003264L * 1024, report.AvailableBytes);
        Assert.Equal((11408716L - 5003264L) * 1024, report.UsedBytes);
    }

    [Fact]
    public void ParseDf_ReadsDataPartitionInBytes()
    {
        var output = """
            Filesystem      1K-blocks     Used Available Use% Mounted on
            /dev/block/dm-5 112233445   6677889  99887766  7% /data
            """;

        var report = AndroidOutputParser.ParseDf(output);

        Assert.Equal(112233445L * 1024, report.TotalBytes);
        Assert.Equal(6677889L * 1024, report.UsedBytes);
        Assert.Equal(99887766L * 1024, report.FreeBytes);
    }

    [Fact]
    public void ParseDf_AcceptsDataUserMountPoint()
    {
        // Real Samsung (Galaxy A54, Android 16): /data is reported mounted at /data/user/0.
        var output = """
            Filesystem       1K-blocks     Used Available Use% Mounted on
            /dev/block/dm-60 110950400 76104664  34714664  69% /data/user/0
            """;

        var report = AndroidOutputParser.ParseDf(output);

        Assert.Equal(110950400L * 1024, report.TotalBytes);
        Assert.Equal(34714664L * 1024, report.FreeBytes);
    }

    [Fact]
    public void ParseDf_ReturnsEmptyWhenNoDataPartition()
    {
        var report = AndroidOutputParser.ParseDf("Filesystem 1K-blocks Used Available Use% Mounted on");

        Assert.Null(report.TotalBytes);
    }
}
