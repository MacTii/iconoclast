using System.Buffers.Binary;
using System.Text;

namespace Iconoclast.Infrastructure.Android.Icons;

// ResStringPool chunk shared by compiled XML and resources.arsc. Strings are decoded on first
// access: a large app's pool holds tens of thousands of entries and we only ever need a few.
internal sealed class StringPool
{
    private const uint Utf8Flag = 0x100;

    private readonly byte[] _data;
    private readonly int _offsetsStart;
    private readonly int _stringsStart;
    private readonly bool _utf8;
    private readonly string?[] _cache;

    public StringPool(byte[] data, int chunkStart)
    {
        _data = data;
        var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(chunkStart + 2));
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(chunkStart + 8));
        var flags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(chunkStart + 16));
        _stringsStart = chunkStart + (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(chunkStart + 20));
        _offsetsStart = chunkStart + headerSize;
        _utf8 = (flags & Utf8Flag) != 0;
        _cache = new string?[count];
    }

    public int Count => _cache.Length;

    public string? this[uint index] => index < (uint)_cache.Length ? Get((int)index) : null;

    private string Get(int index)
    {
        if (_cache[index] is { } cached)
            return cached;

        var position = _stringsStart + (int)BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(_offsetsStart + index * 4));
        return _cache[index] = _utf8 ? ReadUtf8(position) : ReadUtf16(position);
    }

    private string ReadUtf8(int position)
    {
        // Two length prefixes: the UTF-16 length (unused here) and then the UTF-8 byte length.
        // Each is one byte, or two when the high bit is set.
        _ = ReadLength8(ref position);
        var byteLength = ReadLength8(ref position);
        return Encoding.UTF8.GetString(_data, position, byteLength);
    }

    private string ReadUtf16(int position)
    {
        int length = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(position));
        position += 2;
        if ((length & 0x8000) != 0)
        {
            length = ((length & 0x7FFF) << 16) | BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(position));
            position += 2;
        }

        return Encoding.Unicode.GetString(_data, position, length * 2);
    }

    private int ReadLength8(ref int position)
    {
        int length = _data[position++];
        if ((length & 0x80) != 0)
            length = ((length & 0x7F) << 8) | _data[position++];
        return length;
    }
}
