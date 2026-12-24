using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Iconoclast.Infrastructure.Adb;

namespace Iconoclast.Infrastructure.Android.Icons;

internal interface IApkArchive
{
    Task<byte[]?> ReadAsync(string name, CancellationToken ct = default);
}

// An APK that stays on the device. Instead of pulling the whole file (tens of MB), it reads the
// ZIP central directory from the file's tail once, then fetches individual entries by byte range
// through `adb exec-out` — so resolving an icon transfers only the manifest, resources.arsc and
// the few files the icon is made of.
internal sealed class RemoteApkArchive : IApkArchive
{
    private const uint EocdSignature = 0x06054b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const int LocalHeaderSize = 30;

    // Upper bound for anything read out of an APK; it keeps a crafted size field from allocating
    // GBs. Real resource tables get big: the Google app's resources.arsc is 79 MB, stored uncompressed.
    private const int MaxEntryBytes = 128 * 1024 * 1024;

    private readonly IAdb _adb;
    private readonly string _serial;
    private readonly string _path;
    private readonly long _size;
    private readonly Dictionary<string, Entry> _entries;

    private RemoteApkArchive(IAdb adb, string serial, string path, long size, Dictionary<string, Entry> entries)
    {
        _adb = adb;
        _serial = serial;
        _path = path;
        _size = size;
        _entries = entries;
    }

    public static async Task<RemoteApkArchive?> OpenAsync(IAdb adb, string serial, string path, CancellationToken ct = default)
    {
        var size = await ReadSizeAsync(adb, serial, path, ct);
        if (size < 22)
            return null;

        // APKs carry no ZIP comment, so the End Of Central Directory record is in the last
        // 64 KiB — and for most apps the whole central directory is too.
        var tailLength = (int)Math.Min(size, 64 * 1024);
        var tailStart = size - tailLength;
        var tail = await ReadRangeAsync(adb, serial, path, tailStart, tailLength, ct);
        if (!TryReadEocd(tail, out var cdOffset, out var cdSize) ||
            cdSize <= 0 || cdSize > MaxEntryBytes || cdOffset + cdSize > size)
            return null;

        var directory = cdOffset >= tailStart && cdOffset - tailStart + cdSize <= tail.Length
            ? tail.AsSpan((int)(cdOffset - tailStart), (int)cdSize).ToArray()
            : await ReadRangeAsync(adb, serial, path, cdOffset, (int)cdSize, ct);

        return new RemoteApkArchive(adb, serial, path, size, ReadCentralDirectory(directory));
    }

    private static async Task<long> ReadSizeAsync(IAdb adb, string serial, string path, CancellationToken ct)
    {
        var output = await adb.ShellAsync(serial, $"stat -c %s {Shell.Quote(path)}", ct);
        if (long.TryParse(output.Trim(), out var size))
            return size;

        // Android 4 has no stat.
        var listing = await adb.ShellAsync(serial, $"ls -l {Shell.Quote(path)}", ct);
        return AndroidOutputParser.ParseToolboxSizes(listing, [path]).FirstOrDefault().Size;
    }

    public async Task<byte[]?> ReadAsync(string name, CancellationToken ct = default)
    {
        if (!_entries.TryGetValue(name, out var entry) ||
            entry.CompressedSize > MaxEntryBytes || entry.LocalHeaderOffset >= _size)
            return null;

        // One round trip for header + data: the local header's name/extra fields usually fit in
        // the slack. zipalign can pad the extra field, so re-read with the exact offset if not.
        const int slack = 512;
        var length = (int)Math.Min(_size - entry.LocalHeaderOffset, entry.CompressedSize + LocalHeaderSize + slack);
        var block = await ReadRangeAsync(_adb, _serial, _path, entry.LocalHeaderOffset, length, ct);
        if (block.Length < LocalHeaderSize)
            return null;

        var dataStart = LocalHeaderSize
                        + BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(26))
                        + BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(28));
        byte[] compressed;
        if (dataStart + entry.CompressedSize <= block.Length)
            compressed = block.AsSpan(dataStart, (int)entry.CompressedSize).ToArray();
        else
            compressed = await ReadRangeAsync(_adb, _serial, _path, entry.LocalHeaderOffset + dataStart, (int)entry.CompressedSize, ct);

        return entry.Method switch
        {
            0 => compressed, // stored
            8 => Inflate(compressed),
            _ => null
        };
    }

    // Bounded, because a deflate stream can expand a thousandfold: a crafted APK must not be
    // able to exhaust memory. Over the cap the entry is treated as unreadable.
    private static byte[]? Inflate(byte[] compressed)
    {
        using var source = new MemoryStream(compressed);
        using var inflate = new DeflateStream(source, CompressionMode.Decompress);
        using var result = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = inflate.Read(buffer)) > 0)
        {
            if (result.Length + read > MaxEntryBytes)
                return null;
            result.Write(buffer, 0, read);
        }
        return result.ToArray();
    }

    private static Dictionary<string, Entry> ReadCentralDirectory(byte[] cd)
    {
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var offset = 0;
        while (offset + 46 <= cd.Length && BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset)) == CentralHeaderSignature)
        {
            var method = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 10));
            var compressedSize = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset + 20));
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 28));
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 30));
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(cd.AsSpan(offset + 32));
            var localHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(cd.AsSpan(offset + 42));
            if (offset + 46 + nameLength > cd.Length)
                break;

            var name = Encoding.UTF8.GetString(cd, offset + 46, nameLength);
            entries[name] = new Entry(localHeaderOffset, compressedSize, method);
            offset += 46 + nameLength + extraLength + commentLength;
        }

        return entries;
    }

    private static bool TryReadEocd(byte[] tail, out long cdOffset, out long cdSize)
    {
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i)) != EocdSignature)
                continue;

            cdSize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 12));
            cdOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 16));
            return true;
        }

        cdOffset = cdSize = 0;
        return false;
    }

    // dd seeks to the block holding `start`, and the exact bytes are cut out here. A bare
    // `tail -c +N` reads everything before N, which on shared storage took 1.2 s per read near the
    // end of a 100 MB APK against 0.17 s this way; toybox dd lacks iflag=skip_bytes, hence blocks.
    private const int RangeBlock = 4096;

    private static async Task<byte[]> ReadRangeAsync(IAdb adb, string serial, string path, long start, int length, CancellationToken ct)
    {
        var skip = start / RangeBlock;
        var offset = (int)(start - skip * RangeBlock);
        var count = (offset + length + RangeBlock - 1) / RangeBlock;
        var blocks = await adb.ExecOutAsync(serial,
            $"dd if={Shell.Quote(path)} bs={RangeBlock} skip={skip} count={count} 2>/dev/null", ct);
        return blocks.Length <= offset ? [] : blocks[offset..Math.Min(blocks.Length, offset + length)];
    }

    private sealed record Entry(long LocalHeaderOffset, uint CompressedSize, ushort Method);
}
