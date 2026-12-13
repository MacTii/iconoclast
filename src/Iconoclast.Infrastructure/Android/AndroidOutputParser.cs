using Iconoclast.Domain.Diagnostics;

namespace Iconoclast.Infrastructure.Android;

// Parsowanie tekstowego wyjścia poleceń shella. Trzymane osobno od serwisu,
// bo to najbardziej kruchy fragment (różni producenci, różne wersje Androida)
// i chcemy go testować bez urządzenia.
internal static class AndroidOutputParser
{
    private static readonly char[] NewLines = ['\n', '\r'];

    public static IEnumerable<string> Lines(string output)
        => output.Split(NewLines, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static HashSet<string> ParsePackageNames(string output)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            if (!line.StartsWith("package:", StringComparison.Ordinal))
                continue;

            var value = line["package:".Length..];
            var eq = value.LastIndexOf('=');
            result.Add(eq >= 0 ? value[(eq + 1)..] : value);
        }
        return result;
    }

    // Z "pm list packages -f": package:<ścieżka apk>=<pakiet>
    public static Dictionary<string, string> ParsePackagePaths(string output)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            if (!line.StartsWith("package:", StringComparison.Ordinal))
                continue;

            var value = line["package:".Length..];
            var eq = value.LastIndexOf('=');
            if (eq < 0)
                continue;

            var path = value[..eq];
            var pkg = value[(eq + 1)..];
            if (pkg.Length > 0)
                result[pkg] = path;
        }
        return result;
    }

    public static Dictionary<string, string> ParseGetProp(string output)
    {
        // Linie postaci: [ro.product.model]: [Pixel 7]
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in Lines(output))
        {
            var sep = line.IndexOf("]: [", StringComparison.Ordinal);
            if (sep < 0 || line.Length == 0 || line[0] != '[')
                continue;

            var key = line[1..sep];
            var valStart = sep + 4;
            var end = line.LastIndexOf(']');
            if (end <= valStart)
            {
                result[key] = string.Empty;
                continue;
            }
            result[key] = line[valStart..end];
        }
        return result;
    }

    public static BatteryReport ParseBattery(string output)
    {
        int? level = null, temp = null, voltage = null;
        string? status = null, health = null, technology = null;

        foreach (var line in Lines(output))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
                continue;

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();

            switch (key)
            {
                case "level": level = ParseInt(value); break;
                case "temperature": temp = ParseInt(value); break;
                case "voltage": voltage = ParseInt(value); break;
                case "status": status = BatteryStatus(ParseInt(value)); break;
                case "health": health = BatteryHealth(ParseInt(value)); break;
                case "technology": technology = value.Length > 0 ? value : null; break;
            }
        }

        return new BatteryReport
        {
            LevelPercent = level,
            TemperatureDeciCelsius = temp,
            VoltageMilliVolts = voltage,
            Status = status,
            Health = health,
            Technology = technology
        };
    }

    public static StorageReport ParseDf(string output)
    {
        foreach (var line in Lines(output))
        {
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 6 || tokens[^1] != "/data")
                continue;

            // kolumny od końca: /data  use%  available  used  1K-blocks  filesystem...
            var blocks = ParseLong(tokens[^5]);
            var used = ParseLong(tokens[^4]);
            var available = ParseLong(tokens[^3]);
            if (blocks is null)
                continue;

            const long kib = 1024;
            return new StorageReport
            {
                TotalBytes = blocks * kib,
                UsedBytes = used * kib,
                FreeBytes = available * kib
            };
        }

        return new StorageReport();
    }

    private static int? ParseInt(string value)
        => int.TryParse(value, out var n) ? n : null;

    private static long? ParseLong(string value)
        => long.TryParse(value, out var n) ? n : null;

    private static string? BatteryStatus(int? code) => code switch
    {
        2 => "Ładowanie",
        3 => "Rozładowywanie",
        4 => "Nie ładuje",
        5 => "Naładowana",
        1 => "Nieznany",
        _ => null
    };

    private static string? BatteryHealth(int? code) => code switch
    {
        2 => "Dobra",
        3 => "Przegrzanie",
        4 => "Zużyta",
        5 => "Przepięcie",
        6 => "Awaria",
        7 => "Zimna",
        1 => "Nieznana",
        _ => null
    };
}
