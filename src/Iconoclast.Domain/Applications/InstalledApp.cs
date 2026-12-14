namespace Iconoclast.Domain.Applications;

public sealed record InstalledApp
{
    public required string PackageName { get; init; }
    public string? Label { get; init; }
    public string? VersionName { get; init; }
    public string? ApkPath { get; init; }
    public AppType Type { get; init; } = AppType.User;
    public AppState State { get; init; } = AppState.Enabled;
    public RiskLevel Risk { get; init; } = RiskLevel.Unknown;
    public string? RiskDescription { get; init; }
    public long? SizeBytes { get; init; }

    // What the app keeps on the phone besides its APK, as of the system's last storage scan.
    public long? DataBytes { get; init; }
    public long? CacheBytes { get; init; }
}
