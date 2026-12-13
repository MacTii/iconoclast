namespace Iconoclast.Domain.Diagnostics;

public sealed record MemoryReport
{
    public long? TotalBytes { get; init; }
    public long? AvailableBytes { get; init; }

    public long? UsedBytes => TotalBytes is { } total && AvailableBytes is { } available
        ? total - available
        : null;

    public double? UsedFraction => TotalBytes is > 0 && UsedBytes is { } used
        ? (double)used / TotalBytes.Value
        : null;
}
