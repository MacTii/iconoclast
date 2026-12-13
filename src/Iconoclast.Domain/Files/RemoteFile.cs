namespace Iconoclast.Domain.Files;

public sealed record RemoteFile
{
    public required string Name { get; init; }
    public required string Path { get; init; }
    public bool IsDirectory { get; init; }
    public long? SizeBytes { get; init; }
}
