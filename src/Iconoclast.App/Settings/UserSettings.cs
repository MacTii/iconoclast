using System.Text.Json;

namespace Iconoclast.App.Settings;

// What the app remembers between runs: where the window was and how the app list was filtered.
// Width/Height/X/Y are the normal (not maximized) placement, so un-maximizing returns there.
public sealed record UserSettings
{
    public double? Width { get; init; }
    public double? Height { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }
    public bool Maximized { get; init; }

    public bool ShowSystem { get; init; } = true;
    public bool ShowUser { get; init; } = true;
    public bool BrandOnly { get; init; }
    public bool ShowDetails { get; init; } = true;

    // Phones last reached over Wi-Fi ("ip:port"), reconnected on Refresh until disconnected by hand.
    public IReadOnlyList<string> WifiEndpoints { get; init; } = [];
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Iconoclast", "settings.json");

    // A missing or damaged file just means defaults: settings are a convenience, never a reason
    // for the app not to start.
    public static UserSettings Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path)) ?? new UserSettings()
                : new UserSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new UserSettings();
        }
    }

    public static void Save(string path, UserSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Closing must not fail because the settings could not be written.
        }
    }
}
