using System.Text;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Infrastructure.Adb;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

// Report layouts of Android 4.4, as an Xperia E1 prints them.
public class OldAndroidTests
{
    [Fact]
    public void Permissions_come_from_the_app_or_its_shared_user_and_cannot_be_revoked()
    {
        const string dump = """
            Packages:
              Package [com.example.own] (41b67a18):
                userId=10056 gids=[]
                versionCode=1 targetSdk=18
                User 0:  installed=true blocked=false stopped=false notLaunched=false enabled=0
                  disabledComponents:
                  com.example.own.Listener
                grantedPermissions:
                  android.permission.READ_CONTACTS
                  android.permission.INTERNET
              Package [com.example.phone] (41cc6f00):
                userId=1001 gids=[]
                sharedUser=SharedUserSetting{41b93180 android.uid.phone/1001}

            Shared users:
              SharedUser [android.uid.phone] (41b93180):
                userId=1001 gids=[3004, 3009]
                grantedPermissions:
                  android.permission.CALL_PHONE
            """;

        var apps = PackageDumpParser.ParseAll(dump);

        Assert.Equal(["READ_CONTACTS", "INTERNET"], apps["com.example.own"].Permissions.Select(p => p.ShortName));
        var call = Assert.Single(apps["com.example.phone"].Permissions);
        Assert.Equal(("CALL_PHONE", true, true, false), (call.ShortName, call.Granted, call.IsSensitive, call.IsRuntime));
        var uids = AndroidOutputParser.ParsePackageDumpUids(dump);
        Assert.Equal(["com.example.own"], uids[10056]);
        Assert.Equal(["com.example.phone"], uids[1001]);
    }

    [Fact]
    public void Newer_Android_keeps_revocable_permissions_when_it_prints_shared_users()
    {
        const string dump = """
            Packages:
              Package [com.example.app] (1a2b3c):
                requested permissions:
                  android.permission.CAMERA
                User 0: installed=true
                  runtime permissions:
                    android.permission.CAMERA: granted=true

            Shared users:
              SharedUser [android.uid.system] (1a2b3d):
                install permissions:
                  android.permission.REBOOT: granted=true
            """;

        Assert.True(Assert.Single(PackageDumpParser.Parse(dump).Permissions).IsRuntime);
    }

    [Fact]
    public void Netstats_with_spelled_out_fields()
    {
        const string output = """
            UID stats:
              ident=[[type=MOBILE, subType=COMBINED, subscriberId=00101...]] uid=10056 set=DEFAULT tag=0x0
                NetworkStatsHistory: bucketDuration=7200000
                  bucketStart=1785074400000 activeTime=7200000 rxBytes=1000 rxPackets=3 txBytes=234 txPackets=20 operations=0
                  bucketStart=1700000000000 activeTime=7200000 rxBytes=9 rxPackets=1 txBytes=9 txPackets=1 operations=0
            """;

        var traffic = Assert.Single(AndroidOutputParser.ParseNetstatsUid(output, DateTimeOffset.FromUnixTimeSeconds(1780000000)));

        Assert.Equal((10056, NetworkKind.Mobile, 1234L), (traffic.Uid, traffic.Network, traffic.Bytes));
    }

    [Fact]
    public void Memory_use_ignores_an_impossible_free_figure()
    {
        const string output = "Total PSS by OOM adjustment:\n    43170 kB: System\n           43170 kB: system (pid 953)\n"
            + "Total RAM: 400000 kB\n Free RAM: 1387804 kB (32580 cached pss + 74588 cached + 1280636 free)\n"
            + " Used RAM: 150000 kB (143159 used pss + 2744 buffers)\n";

        var use = AndroidOutputParser.ParseMemoryUse(output)!;

        Assert.Equal(400000L * 1024, use.TotalBytes);
        Assert.Equal(250000L * 1024, use.FreeBytes);
        Assert.Equal(43170L * 1024, Assert.Single(use.Processes).Bytes);
    }

    [Fact]
    public void Boot_receivers_are_read_from_the_receiver_table_only()
    {
        const string output = """
            Activity Resolver Table:
              Non-Data Actions:
                  android.intent.action.BOOT_COMPLETED:
                    41000000 com.example.activity/.Main filter 41000001
            Receiver Resolver Table:
              Non-Data Actions:
                  android.intent.action.BOOT_COMPLETED:
                    41ce6260 com.example.app/.BootReceiver filter 41ca7620
                  com.example.OTHER:
                    41ce6261 com.example.other/.Receiver filter 41ca7621
            """;

        Assert.Equal("com.example.app/.BootReceiver",
            AndroidOutputParser.ReceiversInDump(output, "android.intent.action.BOOT_COMPLETED"));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r\r\n")]
    public void Binary_output_survives_a_terminal(string newline)
    {
        const string original = "PK\n\r\n\r\r\n\r x\n\n\r";

        var restored = AdvancedSharpAdb.RestoreNewlines(Encoding.Latin1.GetBytes(newline + original.Replace("\n", newline)));

        Assert.Equal(original, Encoding.Latin1.GetString(restored));
    }

    [Fact]
    public void Long_commands_are_split_without_losing_a_piece()
    {
        var pieces = Enumerable.Range(0, 300).Select(i => $"echo żółw-{i}").ToList();

        var batches = Shell.Batches(pieces, p => p).ToList();

        Assert.True(batches.Count > 1);
        Assert.Equal(pieces, batches.SelectMany(b => b));
        Assert.All(batches, b => Assert.True(Encoding.UTF8.GetByteCount(string.Join("; ", b)) <= Shell.MaxCommandBytes));
    }

    [Fact]
    public void Kernel_and_cores()
    {
        Assert.Equal("3.4.0-perf", AndroidOutputParser.ParseKernel("Linux version 3.4.0-perf (builder@host) (gcc version 4.7)"));
        Assert.Equal(2, AndroidOutputParser.ParseCpuCount("0-1\n"));
        Assert.Equal(8, AndroidOutputParser.ParseCpuCount("0-3,4-7"));
        Assert.Null(AndroidOutputParser.ParseCpuCount("cat: No such file"));
    }
}
