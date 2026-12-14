namespace Iconoclast.Domain.Devices;

public sealed record Device
{
    public required string Serial { get; init; }
    public string? Manufacturer { get; init; }
    public string? Model { get; init; }
    public string? AndroidVersion { get; init; }
    public int? SdkLevel { get; init; }
    public DeviceConnectionState State { get; init; } = DeviceConnectionState.Unknown;

    public string DisplayName
    {
        get
        {
            var name = $"{Manufacturer} {Model}".Trim();
            return string.IsNullOrWhiteSpace(name) ? Serial : name;
        }
    }

    // adb addresses a wireless device as "ip:port"; a USB serial never contains a colon.
    public bool IsWireless => Serial.Contains(':');
}
