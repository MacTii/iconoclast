namespace Iconoclast.Domain.Diagnostics;

public sealed record BatteryReport
{
    public int? LevelPercent { get; init; }
    public string? Status { get; init; }
    public string? Health { get; init; }
    public string? Technology { get; init; }
    public int? VoltageMilliVolts { get; init; }

    // dumpsys podaje temperaturę w dziesiątych stopnia Celsjusza
    public int? TemperatureDeciCelsius { get; init; }

    public double? TemperatureCelsius => TemperatureDeciCelsius is { } t ? t / 10.0 : null;
}
