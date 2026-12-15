namespace Iconoclast.Domain.Files;

public enum CleanupKind
{
    // Downloaded installers: once the app is installed the file only takes space.
    Installer,
    // A big file outside app folders: videos, archives, old backups.
    LargeFile,
    // The gallery's thumbnail cache; Android rebuilds it as needed.
    ThumbnailCache
}

// For installers, ApkPackage is the app inside and ApkInstalled whether it is on the phone;
// both stay null when the file could not be read.
public sealed record CleanupCandidate(
    string Path, long Bytes, DateTimeOffset? Modified, CleanupKind Kind, bool IsDirectory = false,
    string? ApkPackage = null, bool? ApkInstalled = null)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('/'));
}

public sealed record FolderUsage(string Path, long Bytes)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('/'));
}

// What fills the shared storage (/sdcard) and what could go. Folders are the top level only.
public sealed record CleanupReport(IReadOnlyList<FolderUsage> Folders, IReadOnlyList<CleanupCandidate> Candidates);
