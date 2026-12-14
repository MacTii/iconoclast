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
}
