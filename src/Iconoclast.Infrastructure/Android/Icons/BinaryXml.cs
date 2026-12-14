using System.Buffers.Binary;

namespace Iconoclast.Infrastructure.Android.Icons;

internal sealed record XmlAttribute(string Name, uint ResourceId, string? RawValue, ResValue Value);

internal sealed class XmlNode(string name)
{
    public string Name { get; } = name;
    public List<XmlAttribute> Attributes { get; } = [];
    public List<XmlNode> Children { get; } = [];

    // Attributes are matched by resource id first (stable even when an optimizer strips the
    // attribute names from the string pool), and by name as a fallback.
    public XmlAttribute? Attr(AndroidAttr attr) =>
        Attributes.FirstOrDefault(a => a.ResourceId == attr.Id) ??
        Attributes.FirstOrDefault(a => a.Name == attr.Name);

    public float Float(AndroidAttr attr, float fallback = 0f) =>
        Attr(attr) is { } a ? (a.Value.Type == ResValue.TypeString && float.TryParse(a.RawValue,
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : a.Value.AsFloat())
        : fallback;

    public XmlNode? FirstChild => Children.Count > 0 ? Children[0] : null;
}

// Reader for Android's compiled ("binary") XML, as found in AndroidManifest.xml and res/*.xml
// inside an APK. Builds a plain element tree; namespaces and text nodes are dropped because
// icon resolution only ever looks at element names and their attributes.
internal static class BinaryXml
{
    private const ushort XmlChunk = 0x0003;
    private const ushort StringPoolChunk = 0x0001;
    private const ushort ResourceMapChunk = 0x0180;
    private const ushort StartElementChunk = 0x0102;
    private const ushort EndElementChunk = 0x0103;

    public static XmlNode? Parse(byte[] data)
    {
        if (data.Length < 8 || BinaryPrimitives.ReadUInt16LittleEndian(data) != XmlChunk)
            return null;

        var end = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)), (uint)data.Length);
        var position = (int)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));

        StringPool? strings = null;
        uint[] resourceIds = [];
        var stack = new Stack<XmlNode>();
        XmlNode? root = null;

        while (position + 8 <= end)
        {
            var type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(position));
            var headerSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(position + 2));
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + 4));
            if (size < 8 || position + size > end)
                break;

            switch (type)
            {
                case StringPoolChunk:
                    strings = new StringPool(data, position);
                    break;

                case ResourceMapChunk:
                    resourceIds = new uint[(size - headerSize) / 4];
                    for (var i = 0; i < resourceIds.Length; i++)
                        resourceIds[i] = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(position + headerSize + i * 4));
                    break;

                case StartElementChunk when strings is not null:
                    var element = ReadElement(data, position + headerSize, strings, resourceIds);
                    if (stack.TryPeek(out var parent))
                        parent.Children.Add(element);
                    else
                        root ??= element;
                    stack.Push(element);
                    break;

                case EndElementChunk:
                    stack.TryPop(out _);
                    break;
            }

            position += size;
        }

        return root;
    }

    private static XmlNode ReadElement(byte[] data, int ext, StringPool strings, uint[] resourceIds)
    {
        var nameIndex = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(ext + 4));
        var attributeStart = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(ext + 8));
        var attributeSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(ext + 10));
        var attributeCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(ext + 12));

        var node = new XmlNode(strings[nameIndex] ?? "");
        for (var i = 0; i < attributeCount; i++)
        {
            var a = ext + attributeStart + i * attributeSize;
            var attrName = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(a + 4));
            var raw = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(a + 8));
            var valueType = data[a + 15];
            var valueData = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(a + 16));

            node.Attributes.Add(new XmlAttribute(
                strings[attrName] ?? "",
                attrName < resourceIds.Length ? resourceIds[attrName] : 0,
                raw == uint.MaxValue ? null : strings[raw],
                new ResValue(valueType, valueData)));
        }

        return node;
    }
}
