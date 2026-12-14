using System.Buffers.Binary;

namespace Iconoclast.Infrastructure.Android.Icons;

// One configuration-specific value of a resource. Density uses Android's dpi numbers
// (160 = mdpi … 640 = xxxhdpi); 0 means unspecified, 0xFFFE anydpi, 0xFFFF nodpi.
// Language and Country hold the two ASCII letters of the locale qualifier as stored
// (see Locale), or 0 when the configuration has no locale.
internal readonly record struct ResourceEntry(ushort Density, ushort SdkVersion, ushort Language, ushort Country, ResValue Value)
{
    public static ushort Locale(char first, char second) => (ushort)(first | (second << 8));
}

// Reader for resources.arsc: maps resource ids to their per-configuration values. Only simple
// (non-bag) entries are kept — file paths, colours, references and strings are all an icon needs.
internal sealed class ResourceTable
{
    public const ushort DensityAny = 0xFFFE;
    public const ushort DensityNone = 0xFFFF;

    private const ushort TableChunk = 0x0002;
    private const ushort StringPoolChunk = 0x0001;
    private const ushort PackageChunk = 0x0200;
    private const ushort TypeChunk = 0x0201;

    private const byte FlagSparse = 0x01;
    private const byte FlagOffset16 = 0x02;
    private const ushort EntryFlagComplex = 0x0001;
    private const ushort EntryFlagCompact = 0x0008;

    private readonly Dictionary<uint, List<ResourceEntry>> _entries = [];
    private StringPool? _globalStrings;

    private ResourceTable() { }

    public static ResourceTable? Parse(byte[] data)
    {
        if (data.Length < 12 || BinaryPrimitives.ReadUInt16LittleEndian(data) != TableChunk)
            return null;

        var table = new ResourceTable();
        var end = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)), (uint)data.Length);
        var position = (int)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));

        while (position + 8 <= end)
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(position));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + 4));
            if (size < 8 || position + size > end)
                break;

            if (type == StringPoolChunk)
                table._globalStrings ??= new StringPool(data, position);
            else if (type == PackageChunk)
                table.ReadPackage(data, position, size);

            position += size;
        }

        return table;
    }

    public IReadOnlyList<ResourceEntry> Lookup(uint resourceId) =>
        _entries.TryGetValue(resourceId, out var list) ? list : [];

    // File paths and other string values live in the table's global pool.
    public string? GetString(ResValue value) =>
        value.Type == ResValue.TypeString ? _globalStrings?[value.Data] : null;

    private void ReadPackage(byte[] data, int start, int size)
    {
        var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(start + 2));
        var packageId = (byte)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(start + 8));

        var position = start + headerSize;
        var end = start + size;
        while (position + 8 <= end)
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(position));
            var chunkSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + 4));
            if (chunkSize < 8 || position + chunkSize > end)
                break;

            if (type == TypeChunk)
                ReadType(data, position, packageId);

            position += chunkSize;
        }
    }

    private void ReadType(byte[] data, int start, byte packageId)
    {
        var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(start + 2));
        var typeId = data[start + 8];
        var flags = data[start + 9];
        var entryCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(start + 12));
        var entriesStart = start + (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(start + 16));

        // ResTable_config: language +8, country +10, density +14, sdkVersion +24 from its start.
        var config = start + 20;
        var configSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(config));
        var language = configSize >= 12 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(config + 8)) : (ushort)0;
        var country = configSize >= 12 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(config + 10)) : (ushort)0;
        var density = configSize >= 16 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(config + 14)) : (ushort)0;
        var sdk = configSize >= 26 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(config + 24)) : (ushort)0;

        var offsets = start + headerSize;
        for (var i = 0; i < entryCount; i++)
        {
            int index, offset;
            if ((flags & FlagSparse) != 0)
            {
                // Sparse tables list only present entries as (index, offset/4) pairs.
                index = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offsets + i * 4));
                offset = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offsets + i * 4 + 2)) * 4;
            }
            else if ((flags & FlagOffset16) != 0)
            {
                var raw = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offsets + i * 2));
                if (raw == ushort.MaxValue)
                    continue;
                index = i;
                offset = raw * 4;
            }
            else
            {
                var raw = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offsets + i * 4));
                if (raw == uint.MaxValue)
                    continue;
                index = i;
                offset = (int)raw;
            }

            var entry = entriesStart + offset;
            if (entry + 8 > data.Length)
                continue;

            if (ReadEntry(data, entry) is not { } value)
                continue;

            var resourceId = ((uint)packageId << 24) | ((uint)typeId << 16) | (uint)index;
            if (!_entries.TryGetValue(resourceId, out var list))
                _entries[resourceId] = list = [];
            list.Add(new ResourceEntry(density, sdk, language, country, value));
        }
    }

    private static ResValue? ReadEntry(byte[] data, int entry)
    {
        var size = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(entry));
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(entry + 2));

        // Compact entries (aapt2 --enable-compact-entries) store the value type in the high byte
        // of the flags and the data right after, with no separate Res_value.
        if ((flags & EntryFlagCompact) != 0)
            return new ResValue((byte)(flags >> 8), BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entry + 4)));
        if ((flags & EntryFlagComplex) != 0)
            return null;

        var value = entry + size;
        if (value + 8 > data.Length)
            return null;
        return new ResValue(data[value + 3], BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(value + 4)));
    }
}
