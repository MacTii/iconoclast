using Iconoclast.Domain.Ios;

namespace Iconoclast.Application.Ios;

public enum IosSupportState
{
    Ready,
    // pymobiledevice3 is not set up yet, but a Python to set it up with was found.
    NeedsSetup,
    NoPython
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
    IosSupportState SupportState { get; }

    // Creates Iconoclast's own Python environment and installs pymobiledevice3 into it.
    // Reports each step as text.
    Task SetUpAsync(IProgress<string>? progress = null, CancellationToken ct = default);

    Task<IReadOnlyList<IosDevice>> GetDevicesAsync(CancellationToken ct = default);
    Task<IosOverview> GetOverviewAsync(string udid, CancellationToken ct = default);
    Task<IReadOnlyList<IosApp>> GetAppsAsync(string udid, CancellationToken ct = default);

    // File names of the diagnostic reports on the phone; their contents are not read.
    Task<IReadOnlyList<string>> GetCrashReportNamesAsync(string udid, CancellationToken ct = default);
}
