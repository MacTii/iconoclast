namespace Iconoclast.Domain.Applications;

// What the package manager knows about one installed app. Every field is optional: older
// Android versions and stub packages omit some of them.
public sealed record AppDetails
{
    public string? VersionName { get; init; }
    public long? VersionCode { get; init; }
    public int? MinSdk { get; init; }
    public int? TargetSdk { get; init; }
    public DateTime? FirstInstalled { get; init; }
    public DateTime? LastUpdated { get; init; }

    // The package that installed the app (e.g. com.android.vending for the Play Store);
    // null for apps that came with the system image.
    public string? Installer { get; init; }

    public IReadOnlyList<AppPermission> Permissions { get; init; } = [];

    // Memory the app's main process uses right now (PSS); null when it is not running.
    public long? MemoryBytes { get; init; }
}

// IsSensitive marks permissions that reach private data or the device's sensors (Android's
// "dangerous" runtime group plus a few special-access ones): the ones worth a second look.
// IsRuntime marks the ones the user can grant and revoke; install-time permissions are fixed.
public sealed record AppPermission(string Name, bool Granted, bool IsSensitive, bool IsRuntime)
{
    // "android.permission.RECORD_AUDIO" -> "RECORD_AUDIO"; other namespaces stay as they are,
    // since dropping them would hide whose permission it is.
    public string ShortName => Name.StartsWith(AndroidPrefix, StringComparison.Ordinal) ? Name[AndroidPrefix.Length..] : Name;

    private const string AndroidPrefix = "android.permission.";
}
