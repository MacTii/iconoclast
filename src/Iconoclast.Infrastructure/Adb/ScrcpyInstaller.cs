using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Iconoclast.Application.Abstractions;

namespace Iconoclast.Infrastructure.Adb;

// Downloads scrcpy's Windows build from the project's GitHub releases into a per-user folder
// that ScrcpyLocator checks. The version is pinned and each file's hash is the one published
// with the release, so a changed download is never run.
internal sealed class ScrcpyInstaller : IScrcpySetup
{
    private const string PinnedVersion = "5.1";
    private const string VersionFile = "version.txt";

    private static readonly Dictionary<Architecture, (string Build, string Sha256)> Builds = new()
    {
        [Architecture.X64] = ("win64", "c605b06a5875f54dcceecc499dcee0eca0e3102ecfacf738660c12dbcbdc78d4"),
        [Architecture.Arm64] = ("winarm64", "d8ef91552640f896fd79a8d09e0ed7b8dac7fc43263e26e4203b680c7a287ddc"),
        [Architecture.X86] = ("win32", "cc2a110e7caa93f32aa2c9a0cc2d5e8158fabfb07e30e38a276f04839986b641"),
    };

    public bool IsAvailable => ScrcpyLocator.Locate() is not null;

    public string Version => PinnedVersion;

    public bool NeedsUpdate =>
        ScrcpyLocator.Locate() is { } path
        && Path.GetDirectoryName(path) == ScrcpyLocator.DownloadedDirectory
        && !IsCurrent(ScrcpyLocator.DownloadedDirectory);

    // A copy downloaded before versions were recorded has no file, and counts as outdated.
    internal static bool IsCurrent(string folder)
    {
        var file = Path.Combine(folder, VersionFile);
        return File.Exists(file) && File.ReadAllText(file).Trim() == PinnedVersion;
    }

    public bool CanDownload => OperatingSystem.IsWindows() && Builds.ContainsKey(RuntimeInformation.OSArchitecture);

    public async Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!CanDownload)
            throw new AdbException("Install scrcpy with your system's package manager, then try again.");

        var (build, sha256) = Builds[RuntimeInformation.OSArchitecture];
        var name = $"scrcpy-{build}-v{PinnedVersion}";
        var target = ScrcpyLocator.DownloadedDirectory;
        var staging = target + ".download";
        var zipPath = Path.Combine(Path.GetTempPath(), $"iconoclast-{name}-{Guid.NewGuid():N}.zip");
        try
        {
            // The last few percent are left for unpacking.
            await Download.ToFileAsync($"https://github.com/Genymobile/scrcpy/releases/download/v{PinnedVersion}/{name}.zip", zipPath,
                progress is null ? null : new Progress<double>(f => progress.Report(0.95 * f)), ct);

            await using (var stream = File.OpenRead(zipPath))
            {
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct)) != sha256)
                    throw new AdbException("The scrcpy download did not match the published file, so it was not used.");
            }

            Download.TryDelete(staging);
            Directory.CreateDirectory(staging);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                // Only files directly in the release folder, so a path in the archive can never
                // place a file anywhere else.
                foreach (var entry in zip.Entries.Where(e =>
                             e.FullName == $"{name}/{e.Name}" && e.Name.Length > 0 && IsWanted(e.Name)))
                    entry.ExtractToFile(Path.Combine(staging, entry.Name), overwrite: true);
            }
            if (!File.Exists(Path.Combine(staging, "scrcpy.exe")))
                throw new AdbException("The scrcpy download did not contain scrcpy.exe.");
            await File.WriteAllTextAsync(Path.Combine(staging, VersionFile), PinnedVersion, ct);

            Download.TryDelete(target);
            Directory.Move(staging, target);
            progress?.Report(1);
        }
        catch (HttpRequestException ex)
        {
            throw new AdbException($"Could not download scrcpy: {ex.Message}", ex);
        }
        finally
        {
            Download.TryDelete(zipPath);
            Download.TryDelete(staging);
        }
    }

    // scrcpy is pointed at Iconoclast's own adb, so the copy of adb in the release is left out,
    // and so are the helper scripts meant for running it by hand.
    private static bool IsWanted(string fileName) =>
        !fileName.StartsWith("adb", StringComparison.OrdinalIgnoreCase)
        && !fileName.StartsWith("AdbWin", StringComparison.OrdinalIgnoreCase)
        && Path.GetExtension(fileName) is not (".bat" or ".vbs");
}
