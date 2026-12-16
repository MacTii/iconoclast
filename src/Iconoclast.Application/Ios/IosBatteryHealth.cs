using Iconoclast.Domain.Ios;

namespace Iconoclast.Application.Ios;

public sealed record IosBatteryHealth(double? MaximumCapacity, int? CycleCount, int RatedCycles, string Verdict, bool NeedsService)
{
    // Apple recommends a battery service once maximum capacity falls below 80 %.
    private const double ServiceThreshold = 0.80;

    // Settings › Battery shows the nominal capacity against the design capacity; the raw maximum
    // moves with temperature and charge, so it is only the fallback.
    public static IosBatteryHealth From(IosBattery battery, string? productType)
    {
        var rated = IosModelNames.RatedCycles(productType);
        var full = battery.NominalCapacity ?? battery.RawMaxCapacity;
        double? capacity = full is { } f && battery.DesignCapacity is { } d and > 0
            ? Math.Min(1.0, (double)f / d)
            : null;

        var needsService = capacity < ServiceThreshold;
        var verdict = capacity switch
        {
            null => "The phone did not report its battery capacity.",
            < ServiceThreshold => "Below 80 %: Apple recommends a battery service. The phone may slow down under load to avoid shutting off.",
            _ when battery.CycleCount > rated =>
                $"Still above 80 %, past the {rated} cycles Apple rates this battery for. Expect it to wear faster from here.",
            _ => $"Normal wear. Apple rates this battery for 80 % after {rated} full cycles."
        };
        return new IosBatteryHealth(capacity, battery.CycleCount, rated, verdict, needsService);
    }
}
