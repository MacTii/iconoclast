namespace Iconoclast.Domain.Diagnostics;

// One line of batterystats' "Estimated power use": an app (by Linux uid) or a piece of hardware
// such as the screen. Breakdown holds the parts Android lists for it (cpu, wake, wifi, gps…).
public sealed record PowerConsumer(string Name, int? Uid, double MilliampHours, IReadOnlyDictionary<string, double> Breakdown);

// Battery use since the last full charge. Android only counts while the phone runs on battery,
// so a phone kept on a cable has little or nothing here.
public sealed record BatteryUsage
{
    public TimeSpan OnBattery { get; init; }
    public TimeSpan ScreenOffOnBattery { get; init; }
    public int? CapacityMah { get; init; }
    public double? ComputedDrainMah { get; init; }
    public IReadOnlyList<PowerConsumer> Consumers { get; init; } = [];

    // Several packages can share one uid (all of "android.uid.system", for one).
    public IReadOnlyDictionary<int, IReadOnlyList<string>> PackagesByUid { get; init; } =
        new Dictionary<int, IReadOnlyList<string>>();

    // Apps the user took out of battery optimization (Doze), so they can run freely in the background.
    public IReadOnlySet<string> UserDozeExemptions { get; init; } = new HashSet<string>();
}
