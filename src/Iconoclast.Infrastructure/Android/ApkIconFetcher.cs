using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Iconoclast.Infrastructure.Adb;

namespace Iconoclast.Infrastructure.Android;

// Extracts an app's launcher icon straight from its APK on the device, without pulling the
// whole file. An APK is a ZIP: we read its central directory from the tail, pick the best
// raster launcher icon by name convention, then read just that one entry's bytes.
//
// This trades completeness for cost and robustness. We deliberately do NOT parse the binary
// AndroidManifest/resources.arsc to resolve the real icon resource; instead we rely on the
// near-universal "ic_launcher" naming from the Android build tools. Apps that ship only an
// adaptive (vector) icon, or use an unconventional name, yield nothing and the caller keeps
// its monogram placeholder.
internal sealed class ApkIconFetcher
{
    private const uint EocdSignature = 0x06054b50;
    private const uint CentralHeaderSignature = 0x02014b50;

    private readonly IAdb _adb;

    public ApkIconFetcher(IAdb adb) => _adb = adb;

    public async Task<byte[]?> TryGetIconAsync(string serial, string package, string? apkPath, CancellationToken ct = default)
    {
        try
        {
            // Fast path: the base APK we already know about. Most non-split apps keep their icon here.
            if (!string.IsNullOrWhiteSpace(apkPath) && await TryFromApkAsync(serial, apkPath, ct) is { } fromBase)
                return fromBase;

            // Split apps keep the launcher raster in a density split (split_config.xxhdpi.apk),
            // not in base.apk, so fall back to enumerating and trying those (highest density first).
            foreach (var candidate in await DensityCandidatesAsync(serial, package, apkPath, ct))
                if (await TryFromApkAsync(serial, candidate, ct) is { } fromSplit)
                    return fromSplit;

            return null;
        }
        catch
        {
            // Any odd APK layout or transfer hiccup just means no icon; never surface it.
            return null;
        }
    }

    private async Task<byte[]?> TryFromApkAsync(string serial, string apk, CancellationToken ct)
    {
        var size = await StatSizeAsync(serial, apk, ct);
        if (size <= 0)
            return null;

        // The End Of Central Directory record sits at the very end; APKs carry no ZIP comment,
        // so the last 64 KiB always contains it and usually the directory too.
        var tailLength = (int)Math.Min(size, 64 * 1024);
        var tailStart = size - tailLength;
        var tail = await ReadRangeAsync(serial, apk, tailStart, tailLength, ct);
        if (!TryReadEocd(tail, out var cdOffset, out var cdSize) || cdSize <= 0)
            return null;

        byte[] centralDirectory;
        if (cdOffset >= tailStart)
        {
            var start = (int)(cdOffset - tailStart);
            if (start + cdSize > tail.Length)
                return null;
            centralDirectory = tail.AsSpan(start, (int)cdSize).ToArray();
        }
        else
        {
            centralDirectory = await ReadRangeAsync(serial, apk, cdOffset, (int)cdSize, ct);
        }

        if (PickIconEntry(centralDirectory) is not { } entry)
            return null;

        // Read the local header plus the compressed data in one shot; 512 bytes of slack covers
        // the local header's own name and extra fields (which differ from the central
        // directory's), so we avoid a second round trip.
        var blockLength = (int)Math.Min(size - entry.LocalHeaderOffset, entry.CompressedSize + 512);
        var block = await ReadRangeAsync(serial, apk, entry.LocalHeaderOffset, blockLength, ct);

        var raw = Inflate(block, entry);
        return IsSupportedImage(raw) ? raw : null;
    }

    // APK paths (base plus any splits) that could hold the launcher raster, best candidate first:
    // density splits highest-density first, then the base APK. The hint is excluded as already tried.
    private async Task<IReadOnlyList<string>> DensityCandidatesAsync(string serial, string package, string? tried, CancellationToken ct)
    {
        var output = await _adb.ShellAsync(serial, $"pm path {package}", ct);
        var paths = new List<string>();
        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("package:", StringComparison.Ordinal))
                paths.Add(trimmed["package:".Length..]);
        }

        return paths
            .Where(p => p != tried && (DensityRank(p) > 0 || p.EndsWith("base.apk", StringComparison.Ordinal)))
            .OrderByDescending(DensityRank)
            .ThenBy(p => p.EndsWith("base.apk", StringComparison.Ordinal) ? 0 : 1)
            .ToList();
    }

    private static int DensityRank(string path)
    {
        var name = path.ToLowerInvariant();
        // Longest token first: every finer-density name also contains the coarser "hdpi".
        if (name.Contains("xxxhdpi")) return 6;
        if (name.Contains("xxhdpi")) return 5;
        if (name.Contains("xhdpi")) return 4;
        if (name.Contains("hdpi")) return 3;
        if (name.Contains("tvdpi")) return 2;
        if (name.Contains("mdpi")) return 1;
        return 0;
    }

    private async Task<long> StatSizeAsync(string serial, string apk, CancellationToken ct)
    {
        var output = await _adb.ShellAsync(serial, $"stat -c %s {Quote(apk)}", ct);
        return long.TryParse(output.Trim(), out var size) ? size : -1;
    }

    private Task<byte[]> ReadRangeAsync(string serial, string apk, long start, int length, CancellationToken ct)
    {
        // tail -c +N is 1-based from the file start, so skipping `start` bytes needs +(start+1).
        var command = $"tail -c +{start + 1} {Quote(apk)} | head -c {length}";
        return _adb.ExecOutAsync(serial, command, ct);
    }

    private static bool TryReadEocd(byte[] tail, out long cdOffset, out long cdSize)
    {
        cdOffset = 0;
        cdSize = 0;

        // Scan backwards for the EOCD signature (it is near the end, after any comment).
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) != EocdSignature)
                continue;

            cdSize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 12));
            cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 16));
            return true;
        }

        return false;
    }

    private static IconEntry? PickIconEntry(byte[] cd)
    {
        IconEntry? best = null;
        var bestRank = int.MaxValue;
        long bestSize = -1;

        var offset = 0;
        while (offset + 46 <= cd.Length)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset)) != CentralHeaderSignature)
                break;

            var method = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 10));
            var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset + 20));
            var uncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset + 24));
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 28));
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 30));
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 32));
            var localHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset + 42));

            var nameStart = offset + 46;
            if (nameStart + nameLength > cd.Length)
                break;
            var name = Encoding.UTF8.GetString(cd, nameStart, nameLength);

            // Higher density means a bigger file; among equally-ranked names, prefer the largest
            // so the shown icon is crisp after downscaling.
            if (IconRank(name) is { } rank && (rank < bestRank || (rank == bestRank && uncompressedSize > bestSize)))
            {
                best = new IconEntry(localHeaderOffset, compressedSize, method);
                bestRank = rank;
                bestSize = uncompressedSize;
            }

            offset = nameStart + nameLength + extraLength + commentLength;
        }

        return best;
    }

    // Lower rank wins. Matches the conventional launcher-icon names under res/, raster only;
    // partial adaptive layers (foreground/background) are skipped as they are not whole icons.
    private static int? IconRank(string name)
    {
        var lower = name.ToLowerInvariant();
        if (!lower.StartsWith("res/", StringComparison.Ordinal))
            return null;
        if (!lower.EndsWith(".png", StringComparison.Ordinal) && !lower.EndsWith(".webp", StringComparison.Ordinal))
            return null;
        if (lower.Contains("foreground") || lower.Contains("background"))
            return null;

        var file = lower[(lower.LastIndexOf('/') + 1)..];
        if (file.StartsWith("ic_launcher_round", StringComparison.Ordinal))
            return 1;
        if (file.StartsWith("ic_launcher", StringComparison.Ordinal))
            return 0;
        if (file.StartsWith("ic_app", StringComparison.Ordinal) || file.StartsWith("app_icon", StringComparison.Ordinal) ||
            file.StartsWith("icon", StringComparison.Ordinal))
            return 2;

        return null;
    }

    private static byte[] Inflate(byte[] block, IconEntry entry)
    {
        // Re-read the data offset from the local header: its name/extra lengths are authoritative
        // and often differ from the central directory's.
        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(26));
        var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(28));
        var dataStart = 30 + nameLength + extraLength;
        var available = Math.Min((int)entry.CompressedSize, block.Length - dataStart);
        if (available <= 0)
            return [];

        if (entry.Method == 0) // stored, no compression
            return block.AsSpan(dataStart, available).ToArray();

        using var source = new MemoryStream(block, dataStart, available);
        using var inflate = new DeflateStream(source, CompressionMode.Decompress);
        using var result = new MemoryStream();
        inflate.CopyTo(result);
        return result.ToArray();
    }

    private static bool IsSupportedImage(byte[] data)
    {
        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            return true; // PNG
        return data.Length >= 12 &&
               data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
               data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P'; // WEBP
    }

    // Single-quote for the device shell; an embedded quote is closed, escaped and reopened.
    private static string Quote(string path) => "'" + path.Replace("'", "'\\''") + "'";

    private sealed record IconEntry(long LocalHeaderOffset, uint CompressedSize, ushort Method);
}
