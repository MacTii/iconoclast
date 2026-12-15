namespace Iconoclast.Domain.Files;

// A file on the phone with what an incremental copy needs to decide whether it is already on the PC.
public sealed record RemoteFileStat(string Path, long Bytes, DateTimeOffset Modified);
