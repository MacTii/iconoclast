using System.IO.Compression;
using Iconoclast.Application.Abstractions;

namespace Iconoclast.Infrastructure.Adb;

// Downloads Google's platform tools and keeps only adb, in a per-user folder that AdbLocator
// checks. The app's own folder may be read-only (Program Files), the user's local data never is.
internal sealed class PlatformToolsInstaller : IAdbSetup
{
    public bool IsAdbAvailable => AdbLocator.Locate() is not null;

    public string TermsUrl => "https://developer.android.com/tools/releases/platform-tools";

    // Google's stable "latest" links, one per desktop system.
    private static string DownloadUrl =>
        "https://dl.google.com/android/repository/platform-tools-latest-"
        + (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux") + ".zip";

    // adb.exe needs the two Windows USB libraries beside it; the licence notice goes along with them.
    private static readonly string[] Wanted = ["adb", "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "NOTICE.txt"];

    public async Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var target = AdbLocator.DownloadedDirectory;
        var staging = target + ".download";
        var zipPath = Path.Combine(Path.GetTempPath(), $"iconoclast-platform-tools-{Guid.NewGuid():N}.zip");
        try
        {
            // The last few percent are left for unpacking.
            await Download.ToFileAsync(DownloadUrl, zipPath,
                progress is null ? null : new Progress<double>(f => progress.Report(0.95 * f)), ct);

            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                // Only the known file names directly under platform-tools/ are taken, so a path in
                // the archive can never place a file anywhere else.
                foreach (var entry in zip.Entries.Where(e =>
                             e.FullName.StartsWith("platform-tools/", StringComparison.Ordinal)
                             && e.FullName.Count(c => c == '/') == 1
                             && Wanted.Contains(e.Name, StringComparer.Ordinal)))
                    entry.ExtractToFile(Path.Combine(staging, entry.Name), overwrite: true);
            }

            var exe = Path.Combine(staging, OperatingSystem.IsWindows() ? "adb.exe" : "adb");
            if (!File.Exists(exe))
                throw new AdbException("The download from Google did not contain adb.");
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(exe, File.GetUnixFileMode(exe) | UnixFileMode.UserExecute);

            // Swapped in whole, so an interrupted download never leaves a half-written adb behind.
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            Directory.Move(staging, target);
            progress?.Report(1);
        }
        catch (HttpRequestException ex)
        {
            throw new AdbException($"Could not download adb from Google: {ex.Message}", ex);
        }
        finally
        {
            Download.TryDelete(zipPath);
            Download.TryDelete(staging);
        }
    }
}
