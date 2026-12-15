namespace Iconoclast.Infrastructure.Android.Icons;

internal static class ApkManifest
{
    public static XmlNode? Parse(byte[] manifestBytes) =>
        BinaryXml.Parse(manifestBytes) is { Name: "manifest" } manifest ? manifest : null;

    // `package` and `split` are the manifest's own attributes, outside the android: namespace,
    // so they carry no resource id and are matched by name.
    public static string? PlainAttribute(XmlNode node, string name) =>
        node.Attributes.FirstOrDefault(a => a.ResourceId == 0 && a.Name == name)?.RawValue;

    public static string? Package(XmlNode manifest) =>
        PlainAttribute(manifest, "package") is { Length: > 0 } package ? package : null;
}
