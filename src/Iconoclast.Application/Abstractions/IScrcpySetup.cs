namespace Iconoclast.Application.Abstractions;

// Getting scrcpy, the live screen mirror, onto the PC. It is a separate project with its own
// licence and releases, so it is downloaded on the user's request rather than shipped.
public interface IScrcpySetup
{
    bool IsAvailable { get; }

    // The version Iconoclast downloads.
    string Version { get; }

    // The copy in use is one Iconoclast downloaded earlier, of another version. A copy the user
    // put in place is theirs to update.
    bool NeedsUpdate { get; }

    // Iconoclast downloads the Windows build only; elsewhere the system's package manager has it.
    bool CanDownload { get; }

    // Reports progress as a fraction from 0 to 1.
    Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default);
}
