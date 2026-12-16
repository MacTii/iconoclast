namespace Iconoclast.Domain.Ios;

// An iPhone or iPad seen through Apple's USB service. Name and version stay empty until this PC is
// trusted on the phone.
public sealed record IosDevice(string Udid, string? Name, string? ProductType, string? Version, string Connection, bool Paired)
{
    public string ModelName => IosModelNames.Of(ProductType);

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? ModelName : $"{Name} ({ModelName})";
}

public sealed record IosOverview(
    string? Name,
    string? ProductType,
    string? Version,
    string? Build,
    IosStorage Storage,
    IosBattery Battery)
{
    public string ModelName => IosModelNames.Of(ProductType);
}

public sealed record IosStorage(long? Total, long? DataCapacity, long? DataAvailable);

public sealed record IosBattery
{
    public int? Percent { get; init; }
    public bool? Charging { get; init; }
    public bool? ExternalConnected { get; init; }
    public int? CycleCount { get; init; }
    public int? DesignCapacity { get; init; }
    public int? NominalCapacity { get; init; }
    public int? RawMaxCapacity { get; init; }
    // Hundredths of a degree Celsius, as the phone reports it.
    public int? Temperature { get; init; }
    public int? AdapterWatts { get; init; }
}

public sealed record IosApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Version { get; init; }
    public string? Executable { get; init; }
    public long? AppSize { get; init; }
    public long? DataSize { get; init; }
    public IReadOnlyList<string> BackgroundModes { get; init; } = [];
    // Info.plist usage keys (NS…UsageDescription) the app declares, i.e. what it may ask for.
    public IReadOnlyList<string> Usages { get; init; } = [];
    public string? Signer { get; init; }
    public bool IsAppClip { get; init; }

    public long TotalSize => (AppSize ?? 0) + (DataSize ?? 0);
}
