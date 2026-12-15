using Iconoclast.Application.Diagnostics;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Diagnostics;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class MemoryUseTests
{
    // Shaped like `dumpsys meminfo` on Android 8.1, cut short.
    private const string MemInfo = """
        Total PSS by process:
            144,292K: com.google.android.googlequicksearchbox:search (pid 6642)
        Total PSS by OOM adjustment:
            204,850K: Native
                 18,596K: surfaceflinger (pid 437)
            115,356K: System
                115,356K: system (pid 1323)
            163,716K: Visible
                117,340K: com.google.android.gms (pid 14526)
                 38,667K: com.google.android.googlequicksearchbox:interactor (pid 8110)
             76,213K: B Services
                 30,549K: com.example.chat (pid 12219)
            475,187K: Cached
                144,292K: com.google.android.googlequicksearchbox:search (pid 6642)
                 50,074K: com.google.android.gms.unstable (pid 13325)
        Total PSS by category:
            313,005K: Dalvik
        Total RAM: 1,904,000K (status normal)
         Free RAM:   977,819K (  475,187K cached pss +   379,860K cached kernel +   122,772K free)
         Used RAM: 1,282,838K (1,027,174K used pss +   255,664K kernel)
        """;

    [Fact]
    public void Reads_each_process_with_the_group_it_is_kept_in()
    {
        var use = AndroidOutputParser.ParseMemoryUse(MemInfo)!;

        Assert.Equal(1_904_000L * 1024, use.TotalBytes);
        Assert.Equal(977_819L * 1024, use.FreeBytes);
        Assert.Equal(475_187L * 1024, use.CachedBytes);
        Assert.Equal(7, use.Processes.Count);
        var chat = use.Processes.Single(p => p.Name == "com.example.chat");
        Assert.Equal((12219, 30_549L * 1024, ProcessState.Service), (chat.Pid, chat.Bytes, chat.State));
        Assert.Equal(ProcessState.Native, use.Processes.Single(p => p.Name == "surfaceflinger").State);
    }

    [Fact]
    public void A_timed_out_dump_is_not_mistaken_for_an_empty_phone() =>
        Assert.Null(AndroidOutputParser.ParseMemoryUse("\n *** SERVICE 'meminfo' DUMP TIMEOUT (10s) EXPIRED ***\n"));

    [Fact]
    public void Adds_up_an_apps_processes_and_offers_stop_only_for_background_work()
    {
        var use = AndroidOutputParser.ParseMemoryUse(MemInfo)!;
        InstalledApp[] apps =
        [
            new() { PackageName = "com.google.android.googlequicksearchbox", Label = "Google" },
            new() { PackageName = "com.google.android.gms", Label = "Google Play services" },
            new() { PackageName = "com.example.chat", Label = "Chat", Type = AppType.User },
            new() { PackageName = "com.example", Label = "Maker resources", Type = AppType.System },
        ];

        var rows = MemoryAnalyzer.Analyze(use, apps).Rows;

        // Native daemons are left out; their memory is not any app's to free.
        Assert.DoesNotContain(rows, r => r.Name == "surfaceflinger");
        var google = rows.Single(r => r.PackageName == "com.google.android.googlequicksearchbox");
        Assert.Equal((38_667L + 144_292) * 1024, google.Bytes);
        Assert.Equal(ProcessState.Visible, google.State);
        Assert.False(google.CanStop);
        // ".unstable" has no colon but is still a process of Play services.
        Assert.Equal(2, rows.Single(r => r.PackageName == "com.google.android.gms").Processes);
        // Owned by the user app, not by the maker's two-part "com.example" package.
        Assert.True(rows.Single(r => r.PackageName == "com.example.chat").CanStop);
        Assert.Equal("Android system", rows.Single(r => r.PackageName is null).Name);
    }
}
