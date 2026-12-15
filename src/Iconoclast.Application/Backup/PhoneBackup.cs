using System.Text.Json;
using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Messaging;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Files;

namespace Iconoclast.Application.Backup;

public sealed record BackupOptions(bool Photos = true, bool Contacts = true, bool Texts = true, bool AppList = true);

public sealed record BackupProgress(string Step, int Done, int Total);

public sealed record BackupResult(string Folder, int FilesCopied, int FilesAlreadyThere, long BytesCopied, IReadOnlyList<string> Notes);

// Copies what matters off a phone into one folder per device. Running it again only fetches new
// photos: a file already on the PC with the same size is skipped. Contacts, texts and the app list
// are written under the date, so earlier copies are kept.
public sealed class PhoneBackup(IDeviceService device)
{
    // The camera roll and screenshots; app-private media under Android/ is the apps' own business.
    private static readonly string[] MediaFolders = ["/sdcard/DCIM", "/sdcard/Pictures"];
    private const string SharedStorage = "/sdcard/";

    // Each pull is one adb process; this many paths keeps its command line far below Windows' 32K limit.
    private const int PullBatch = 60;

    public async Task<BackupResult> RunAsync(string serial, string deviceName, IReadOnlyList<InstalledApp> apps, string root,
        BackupOptions options, IProgress<BackupProgress>? progress = null, CancellationToken ct = default)
    {
        var folder = Path.Combine(root, SafeName($"{deviceName} ({serial})"));
        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd");
        var notes = new List<string>();
        int copied = 0, skipped = 0;
        long bytes = 0;

        if (options.Contacts)
        {
            progress?.Report(new BackupProgress("Contacts", 0, 1));
            if (await device.GetContactsAsync(serial, ct) is { } contacts)
                await File.WriteAllTextAsync(Path.Combine(folder, $"contacts {stamp}.vcf"), MessageExport.ToVCard(contacts), ct);
            else
                notes.Add("Contacts: the phone does not allow reading them.");
        }

        if (options.Texts)
        {
            progress?.Report(new BackupProgress("Texts", 0, 1));
            if (await device.GetTextMessagesAsync(serial, ct) is { } texts)
                await File.WriteAllTextAsync(Path.Combine(folder, $"texts {stamp}.csv"), MessageExport.ToCsv(texts),
                    new System.Text.UTF8Encoding(true), ct);
            else
                notes.Add("Texts: the phone does not let ADB read them.");
        }

        if (options.AppList)
            await File.WriteAllTextAsync(Path.Combine(folder, $"apps {stamp}.json"), AppListJson(apps), ct);

        if (options.Photos)
        {
            progress?.Report(new BackupProgress("Looking for photos", 0, 1));
            var files = new List<RemoteFileStat>();
            foreach (var media in MediaFolders)
                files.AddRange(await device.ListFilesAsync(serial, media, ct));

            var pending = new List<(RemoteFileStat File, string Local)>();
            foreach (var file in files)
            {
                if (LocalPathFor(folder, file.Path) is not { } local)
                {
                    notes.Add($"Skipped a file with an unusable name: {file.Path}");
                    continue;
                }
                if (File.Exists(local) && new FileInfo(local).Length == file.Bytes)
                    skipped++;
                else
                    pending.Add((file, local));
            }

            var done = 0;
            foreach (var group in pending.GroupBy(p => Path.GetDirectoryName(p.Local)!))
            {
                Directory.CreateDirectory(group.Key);
                foreach (var batch in group.Chunk(PullBatch))
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new BackupProgress("Photos", done, pending.Count));
                    await device.PullFilesAsync(serial, batch.Select(b => b.File.Path).ToList(), group.Key, ct);
                    foreach (var (file, local) in batch)
                    {
                        // The phone's date, so the PC sorts photos by when they were taken, not copied.
                        if (File.Exists(local))
                            File.SetLastWriteTimeUtc(local, file.Modified.UtcDateTime);
                        bytes += file.Bytes;
                    }
                    done += batch.Length;
                    copied += batch.Length;
                }
            }
            progress?.Report(new BackupProgress("Photos", done, pending.Count));
        }

        return new BackupResult(folder, copied, skipped, bytes, notes);
    }

    // Maps /sdcard/DCIM/Camera/x.jpg to <folder>/DCIM/Camera/x.jpg. Android allows characters in
    // names that Windows does not (":", "\", "?"), and a backslash would even act as a separator
    // here, so each segment is cleaned and the result must stay inside the backup folder.
    public static string? LocalPathFor(string folder, string remotePath)
    {
        if (!remotePath.StartsWith(SharedStorage, StringComparison.Ordinal))
            return null;

        var segments = remotePath[SharedStorage.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(SafeName)
            .ToList();
        if (segments.Count == 0 || segments.Any(s => s is "" or "." or ".."))
            return null;

        var root = Path.GetFullPath(folder);
        var local = Path.GetFullPath(Path.Combine([root, .. segments]));
        return local.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? local : null;
    }

    private static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
    }

    // Enough to reinstall the same apps on a new phone: what was installed, from where, which version.
    private static string AppListJson(IReadOnlyList<InstalledApp> apps) =>
        JsonSerializer.Serialize(
            apps.Where(a => a.Type == AppType.User)
                .OrderBy(a => a.Label ?? a.PackageName, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new { package = a.PackageName, name = a.Label, version = a.VersionName, state = a.State.ToString() }),
            new JsonSerializerOptions { WriteIndented = true });
}
