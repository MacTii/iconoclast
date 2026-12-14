using Iconoclast.Domain.Applications;
using Iconoclast.Infrastructure.Adb;
using Iconoclast.Infrastructure.Android.Icons;

namespace Iconoclast.Infrastructure.Android;

// Reads an app's launcher name and icon from its APK in place on the device (see
// RemoteApkArchive), resolving both the way Android does (see IconResolver, LabelResolver).
internal sealed class ApkAppearanceReader
{
    private readonly IAdb _adb;

    public ApkAppearanceReader(IAdb adb) => _adb = adb;

    public async Task<AppAppearance?> ReadAsync(string serial, string package, string? apkPath, CancellationToken ct = default)
    {
        try
        {
            // A package with no APK on the device (a removed preload stub) has nothing to read.
            var basePath = apkPath ?? (await ListApkPathsAsync(serial, package, ct)).FirstOrDefault();
            if (basePath is null)
                return new AppAppearance(null, null);

            if (await OpenAsync(serial, basePath, ct) is not { } baseSource ||
                await baseSource.Archive.ReadAsync("AndroidManifest.xml", ct) is not { } manifestBytes ||
                BinaryXml.Parse(manifestBytes) is not { } manifest)
                return null;

            var label = LabelResolver.Resolve(manifest, [baseSource]);
            var icon = await new IconResolver([baseSource]).ResolveAppIconAsync(manifest, ct);

            // Split-installed apps move density-specific resources into split_config.<dpi>.apk,
            // each with its own resource table; only then are the splits worth reading.
            if (icon is null)
            {
                var sources = new List<ApkSource> { baseSource };
                foreach (var split in (await ListApkPathsAsync(serial, package, ct)).Where(IsDensitySplit))
                    if (await OpenAsync(serial, split, ct) is { } source)
                        sources.Add(source);

                if (sources.Count > 1)
                    icon = await new IconResolver(sources).ResolveAppIconAsync(manifest, ct);
            }

            return new AppAppearance(label, icon is null ? null : IconRenderer.Render(icon));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unusual APK layout or a transfer hiccup: report "could not read" so the caller
            // keeps its placeholder now and may retry on a later run.
            return null;
        }
    }

    private async Task<ApkSource?> OpenAsync(string serial, string path, CancellationToken ct)
    {
        if (await RemoteApkArchive.OpenAsync(_adb, serial, path, ct) is not { } archive ||
            await archive.ReadAsync("resources.arsc", ct) is not { } arsc ||
            ResourceTable.Parse(arsc) is not { } table)
            return null;

        return new ApkSource(archive, table);
    }

    // `pm path` lists the base APK first, then any splits.
    private async Task<IReadOnlyList<string>> ListApkPathsAsync(string serial, string package, CancellationToken ct)
    {
        var output = await _adb.ShellAsync(serial, $"pm path {Shell.Package(package)}", ct);
        return output.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("package:", StringComparison.Ordinal))
            .Select(line => line["package:".Length..])
            .ToList();
    }

    private static bool IsDensitySplit(string path)
    {
        var file = Path.GetFileName(path);
        return file.StartsWith("split_config.", StringComparison.Ordinal) && file.Contains("dpi", StringComparison.Ordinal);
    }
}
