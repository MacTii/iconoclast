using Iconoclast.Domain.Ios;

namespace Iconoclast.Application.Ios;

// Turns what an app declares in its Info.plist into words. iOS does not let a computer read which
// of these the user actually allowed, so they describe what the app may ask for or do, not
// what it has.
public static class IosAppTraits
{
    // Apple signs every App Store and TestFlight app with this identity; any other signer means
    // the app was installed with a company's enterprise certificate or a developer's own.
    public const string AppStoreSigner = "Apple iPhone OS Application Signing";

    private static readonly (string Key, string Label)[] UsageLabels =
    [
        ("NSLocationAlwaysAndWhenInUseUsageDescription", "Location, also in background"),
        ("NSLocationAlwaysUsageDescription", "Location, also in background"),
        ("NSLocationWhenInUseUsageDescription", "Location"),
        ("NSMicrophoneUsageDescription", "Microphone"),
        ("NSCameraUsageDescription", "Camera"),
        ("NSContactsUsageDescription", "Contacts"),
        ("NSPhotoLibraryUsageDescription", "Photos"),
        ("NSCalendarsUsageDescription", "Calendar"),
        ("NSCalendarsFullAccessUsageDescription", "Calendar"),
        ("NSRemindersUsageDescription", "Reminders"),
        ("NSHealthShareUsageDescription", "Health data"),
        ("NSMotionUsageDescription", "Motion & fitness"),
        ("NSBluetoothAlwaysUsageDescription", "Bluetooth"),
        ("NSLocalNetworkUsageDescription", "Local network"),
        ("NSUserTrackingUsageDescription", "Tracking across apps"),
        ("NSFaceIDUsageDescription", "Face ID"),
        ("NSSpeechRecognitionUsageDescription", "Speech recognition"),
        ("NSAppleMusicUsageDescription", "Media library"),
        ("NSHomeKitUsageDescription", "Home devices"),
    ];

    // Only the modes that keep an app doing something the user would notice or care about.
    // "remote-notification" and "fetch" are near universal and say little on their own.
    private static readonly Dictionary<string, string> BackgroundLabels = new(StringComparer.Ordinal)
    {
        ["location"] = "Follows location in background",
        ["audio"] = "Plays or records audio in background",
        ["voip"] = "Calls",
        ["bluetooth-central"] = "Talks to Bluetooth devices",
        ["bluetooth-peripheral"] = "Acts as a Bluetooth device",
        ["external-accessory"] = "Accessories",
        ["processing"] = "Background processing",
        ["push-to-talk"] = "Push to talk",
        ["screen-capture"] = "Screen capture",
    };

    public static IReadOnlyList<string> CanAskFor(IosApp app)
    {
        var labels = UsageLabels.Where(u => app.Usages.Contains(u.Key)).Select(u => u.Label).Distinct().ToList();
        // Background location includes the plain kind; listing both says the same thing twice.
        if (labels.Contains("Location, also in background"))
            labels.Remove("Location");
        return labels;
    }

    public static IReadOnlyList<string> InBackground(IosApp app) =>
        app.BackgroundModes.Select(m => BackgroundLabels.GetValueOrDefault(m)).OfType<string>().Distinct().ToList();

    public static bool IsOutsideAppStore(IosApp app) =>
        app.Signer is { } signer && !string.Equals(signer, AppStoreSigner, StringComparison.Ordinal);
}
