using Iconoclast.Application.Ios;
using Iconoclast.Domain.Ios;

namespace Iconoclast.Infrastructure.Demo;

// A fictional iPhone for --demo and the README screenshots.
internal sealed class DemoIosDeviceService : IIosDeviceService
{
    private const string Udid = "demo-iphone-15";

    public IosSupportState SupportState => IosSupportState.Ready;

    public Task SetUpAsync(IProgress<string>? progress = null, CancellationToken ct = default) => Task.CompletedTask;

    public Task<IReadOnlyList<IosDevice>> GetDevicesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<IosDevice>>([new IosDevice(Udid, "Demo iPhone", "iPhone15,4", "18.2", "USB", true)]);

    public Task<IosOverview> GetOverviewAsync(string udid, CancellationToken ct = default) =>
        Task.FromResult(new IosOverview("Demo iPhone", "iPhone15,4", "18.2", "22C152",
            new IosStorage(128_000_000_000, 111_000_000_000, 38_500_000_000),
            new IosBattery
            {
                Percent = 72, Charging = false, ExternalConnected = true, CycleCount = 418,
                DesignCapacity = 3349, NominalCapacity = 2980, RawMaxCapacity = 3012, Temperature = 2710
            }));

    public Task<IReadOnlyList<IosApp>> GetAppsAsync(string udid, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<IosApp>>(
        [
            App("com.example.photostream", "PhotoStream", "PhotoStream", 412, 3_850,
                ["fetch", "remote-notification", "processing"],
                ["NSPhotoLibraryUsageDescription", "NSCameraUsageDescription", "NSLocationWhenInUseUsageDescription"]),
            App("com.example.chatwave", "ChatWave", "ChatWave", 286, 2_140,
                ["voip", "audio", "remote-notification", "fetch"],
                ["NSContactsUsageDescription", "NSMicrophoneUsageDescription", "NSCameraUsageDescription", "NSPhotoLibraryUsageDescription"]),
            App("com.example.runtrack", "RunTrack", "RunTrack", 148, 620,
                ["location", "bluetooth-central", "remote-notification"],
                ["NSLocationAlwaysAndWhenInUseUsageDescription", "NSLocationWhenInUseUsageDescription", "NSMotionUsageDescription", "NSHealthShareUsageDescription", "NSBluetoothAlwaysUsageDescription"]),
            App("com.example.streamly", "Streamly", "Streamly", 190, 1_480, ["audio", "fetch"], ["NSLocalNetworkUsageDescription"]),
            App("com.example.shopnow", "ShopNow", "ShopNow", 233, 310, ["remote-notification", "fetch"],
                ["NSUserTrackingUsageDescription", "NSCameraUsageDescription", "NSLocationWhenInUseUsageDescription"]),
            App("com.example.notes", "Quick Notes", "QuickNotes", 38, 12, [], ["NSFaceIDUsageDescription"]),
            App("com.fastboost.vpnfree", "Free VPN Booster", "VPNBooster", 52, 96, ["location", "fetch", "audio"],
                ["NSLocationAlwaysAndWhenInUseUsageDescription", "NSContactsUsageDescription", "NSUserTrackingUsageDescription"],
                signer: "iPhone Distribution: Fastboost Ltd"),
        ]);

    public Task<IReadOnlyList<string>> GetCrashReportNamesAsync(string udid, CancellationToken ct = default)
    {
        var day = DateTime.Now.Date;
        string Name(string process, int daysAgo, int hour) => $"{process}-{day.AddDays(-daysAgo):yyyy-MM-dd}-{hour:00}1500.ips.synced";
        return Task.FromResult<IReadOnlyList<string>>(
        [
            Name("panic-full", 3, 4),
            Name("JetsamEvent", 1, 21), Name("JetsamEvent", 2, 19), Name("JetsamEvent", 6, 8),
            Name("ChatWave", 0, 9), Name("ChatWave", 2, 14), Name("ChatWave", 5, 11),
            Name("ExcUserFault_PhotoStream", 4, 10),
            Name("VPNBooster.cpu_resource", 1, 3), Name("VPNBooster.cpu_resource", 3, 2),
            Name("PhotoStream.diskwrites_resource", 2, 13),
            Name("WiFiLQMMetrics", 1, 12), Name("SiriSearchFeedback", 1, 12),
        ]);
    }

    private static IosApp App(string id, string name, string executable, int appMb, int dataMb,
        string[] background, string[] usages, string signer = IosAppTraits.AppStoreSigner) => new()
    {
        Id = id, Name = name, Executable = executable, Version = "4.2.1",
        AppSize = appMb * 1_000_000L, DataSize = dataMb * 1_000_000L,
        BackgroundModes = background, Usages = usages, Signer = signer
    };
}
