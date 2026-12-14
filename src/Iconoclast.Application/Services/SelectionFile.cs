using System.Text.Json;
using System.Text.Json.Serialization;

namespace Iconoclast.Application.Services;

// A saved set of ticked packages, so a debloat worked out on one phone can be repeated on
// another of the same model. Importing only ticks rows; nothing is applied until the user
// picks an action, so a file from an untrusted source cannot change a phone by itself.
public static class SelectionFile
{
    private const string Format = "iconoclast-selection";
    private const int Version = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Write(IEnumerable<string> packages, string? device) =>
        JsonSerializer.Serialize(new Document(Format, Version, device, packages.Order(StringComparer.Ordinal).ToList()), Options);

    // Throws FormatException with a message fit for the status bar when the file is not ours.
    public static IReadOnlyList<string> Read(string json)
    {
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize<Document>(json, Options);
        }
        catch (JsonException)
        {
            throw new FormatException("This is not an Iconoclast selection file.");
        }

        if (document is not { Format: Format } || document.Packages is null)
            throw new FormatException("This is not an Iconoclast selection file.");
        if (document.Version > Version)
            throw new FormatException("This selection file comes from a newer Iconoclast; update the app to open it.");

        return document.Packages.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).ToList();
    }

    private sealed record Document(string? Format, int Version, string? Device, List<string>? Packages);
}
