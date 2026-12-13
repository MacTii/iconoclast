namespace Iconoclast.Domain.Diagnostics;

public sealed record StorageReport
{
    public long? TotalBytes { get; init; }
    public long? UsedBytes { get; init; }
    public long? FreeBytes { get; init; }

    public double? UsedFraction => TotalBytes is > 0 && UsedBytes is { } used
        ? (double)used / TotalBytes.Value
        : null;
}
