using Iconoclast.Domain.Ios;

namespace Iconoclast.Application.Ios;

// What reading iPhones still lacks on this computer; SetUpAsync downloads all of it.
[Flags]
public enum IosSetupParts
{
    None = 0,
    // pymobiledevice3 and the private Python it runs on.
    Library = 1,
    // Apple's USB driver and the service that lets programs talk to the phone over it. Windows
    // has neither on its own; Apple ships them in iTunes, Apple Devices and on their own.
    AppleDriver = 2,
    // pymobiledevice3 is installed, but not the version this Iconoclast was built against. The
    // old one is still used meanwhile; most updates read the phone the same way.
    LibraryUpdate = 4
}

// Why the phone could not be read; each needs a different step from the user.
public enum IosErrorKind
{
    Failed,
    NoDriver,
    NoDevice,
    Locked,
    TrustPending,
    TrustDenied,
    NotPaired
}

public sealed class IosException(IosErrorKind kind, string message) : Exception(message)
{
    public IosErrorKind Kind { get; } = kind;
}

// Read-only access to iPhones over Apple's USB service, through pymobiledevice3.
public interface IIosDeviceService
{
    IosSetupParts MissingParts { get; }

    // Installs whatever MissingParts names. Reports each step as text.
    Task SetUpAsync(IProgress<string>? progress = null, CancellationToken ct = default);

    Task<IReadOnlyList<IosDevice>> GetDevicesAsync(CancellationToken ct = default);
    Task<IosOverview> GetOverviewAsync(string udid, CancellationToken ct = default);
    Task<IReadOnlyList<IosApp>> GetAppsAsync(string udid, CancellationToken ct = default);

    // File names of the diagnostic reports on the phone; their contents are not read.
    Task<IReadOnlyList<string>> GetCrashReportNamesAsync(string udid, CancellationToken ct = default);
}
