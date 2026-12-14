using System.IO.Compression;
using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Applications;
using Iconoclast.Infrastructure.Android.Icons;

namespace Iconoclast.Infrastructure.Android;

// Reads package name, version and launcher name from an APK on the PC, with the same manifest
// and resource parsers that read APKs on the phone.
internal sealed class LocalApkInspector : IApkInspector
{
    public ApkInfo? Inspect(string localPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(localPath);
            var archive = new LocalApkArchive(zip);
            if (archive.Read("AndroidManifest.xml") is not { } manifestBytes ||
                BinaryXml.Parse(manifestBytes) is not { Name: "manifest" } manifest ||
                PlainAttribute(manifest, "package") is not { Length: > 0 } package)
                return null;

            var split = PlainAttribute(manifest, "split");
            string? label = null;
            // A split carries no app label; only the base APK's resource table can resolve it.
            if (split is null && archive.Read("resources.arsc") is { } arsc && ResourceTable.Parse(arsc) is { } table)
                label = LabelResolver.Resolve(manifest, [new ApkSource(archive, table)]);

            return new ApkInfo(package, manifest.Attr(AndroidAttr.VersionName)?.RawValue, label, split);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Not a ZIP, truncated, or unreadable: not an APK we can install.
            return null;
        }
    }

    // `package` and `split` are the manifest's own attributes, outside the android: namespace,
    // so they carry no resource id and are matched by name.
    private static string? PlainAttribute(XmlNode node, string name) =>
        node.Attributes.FirstOrDefault(a => a.ResourceId == 0 && a.Name == name)?.RawValue;

    private sealed class LocalApkArchive(ZipArchive zip) : IApkArchive
    {
        // Same ceiling as for APKs on the phone: a crafted size must not allocate gigabytes.
        private const long MaxEntryBytes = 128 * 1024 * 1024;

        public Task<byte[]?> ReadAsync(string name, CancellationToken ct = default) => Task.FromResult(Read(name));

        public byte[]? Read(string name)
        {
            if (zip.GetEntry(name) is not { } entry || entry.Length > MaxEntryBytes)
                return null;

            using var stream = entry.Open();
            using var buffer = new MemoryStream((int)entry.Length);
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }
}
