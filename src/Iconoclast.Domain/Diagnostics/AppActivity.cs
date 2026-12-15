namespace Iconoclast.Domain.Diagnostics;

// How long ago Android last saw each app in use, from its app-standby records. That clock runs only
// while the phone is on, so days spent switched off are not counted. Null: Android has no record of
// the app ever being used.
public sealed record AppActivity(IReadOnlyDictionary<string, TimeSpan?> SinceLastUse)
{
    // Apps with an icon in the app drawer; null when the phone cannot say.
    public IReadOnlySet<string>? Launchable { get; init; }

    // In the phone's local time.
    public IReadOnlyDictionary<string, DateTime> FirstInstalled { get; init; } = new Dictionary<string, DateTime>();
}
