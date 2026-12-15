using Iconoclast.Domain.Applications;

namespace Iconoclast.Domain.Security;

// Raw security-relevant state read from the phone, before any judgement is made about it.
// Null means "could not be read on this phone", which the checks treat as no evidence either way.
public sealed record SecuritySnapshot
{
    // As the phone reports it, "YYYY-MM-DD".
    public string? SecurityPatch { get; init; }
    public bool? Encrypted { get; init; }

    // A su binary on the system, or a debuggable build: either way apps can gain root.
    public bool Rooted { get; init; }

    // Google's on-device app verification (Play Protect's scan of installed apps).
    public bool? AppVerificationOn { get; init; }

    // Packages holding each powerful system role.
    public IReadOnlySet<string> AccessibilityServices { get; init; } = new HashSet<string>();
    public IReadOnlySet<string> NotificationListeners { get; init; } = new HashSet<string>();
    public IReadOnlySet<string> DeviceAdmins { get; init; } = new HashSet<string>();

    // Packages with an icon on the home screen; null when the phone could not list them.
    public IReadOnlySet<string>? LauncherPackages { get; init; }
    public string? DefaultSmsApp { get; init; }

    // Installer and granted permissions per package.
    public IReadOnlyDictionary<string, AppDetails> Packages { get; init; } = new Dictionary<string, AppDetails>();
}
