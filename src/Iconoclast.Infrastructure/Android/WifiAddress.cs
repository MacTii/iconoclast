using System.Text.RegularExpressions;

namespace Iconoclast.Infrastructure.Android;

// Addresses typed by the user and the text adb answers with when connecting or pairing.
internal static partial class WifiAddress
{
    // "192.168.0.12", "192.168.0.12:5555" or a host name; null when it is none of those, or has
    // no port and `defaultPort` is null.
    public static string? Normalize(string text, int? defaultPort)
    {
        var match = AddressPattern().Match(text.Trim());
        if (!match.Success)
            return null;
        var host = match.Groups["host"].Value;
        if (match.Groups["port"].Success)
            return int.TryParse(match.Groups["port"].Value, out var port) && port is > 0 and <= 65535 ? $"{host}:{port}" : null;
        return defaultPort is { } fallback ? $"{host}:{fallback}" : null;
    }

    // adb prints "connected to x" or "already connected to x" on success, and exits zero either way.
    public static bool IsConnected(string adbOutput) =>
        adbOutput.Contains("connected to", StringComparison.OrdinalIgnoreCase)
        && !adbOutput.Contains("failed", StringComparison.OrdinalIgnoreCase)
        && !adbOutput.Contains("cannot", StringComparison.OrdinalIgnoreCase)
        && !adbOutput.Contains("unable", StringComparison.OrdinalIgnoreCase);

    // `adb mdns services` lists "name<TAB>_adb-tls-connect._tcp<TAB>192.168.0.12:41523" for each
    // paired phone ready for connections; the pairing service has its own, different type.
    public static string? FindConnectService(string mdnsOutput, string host) =>
        mdnsOutput.Split('\n')
            .Where(line => line.Contains("_adb-tls-connect", StringComparison.Ordinal))
            // adb on Windows ends lines with \r\n; splitting on \r too keeps it off the port.
            .Select(line => line.Split((char[])['\t', ' ', '\r'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
            .FirstOrDefault(endpoint => endpoint is not null && endpoint.StartsWith(host + ":", StringComparison.Ordinal));

    [GeneratedRegex(@"^(?<host>[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?)(:(?<port>\d{1,5}))?$")]
    private static partial Regex AddressPattern();
}
