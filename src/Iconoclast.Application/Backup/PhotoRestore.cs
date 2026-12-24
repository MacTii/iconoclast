using Iconoclast.Application.Abstractions;
using Iconoclast.Domain.Files;

namespace Iconoclast.Application.Backup;

// A photo now on the phone, and the copy on the PC it came from.
public sealed record RestoredPhoto(string Remote, string Local, long Bytes);

public sealed record PhotoRestoreResult(IReadOnlyList<RestoredPhoto> Added, int AlreadyThere, int Planned, string? Error, bool Stopped);

// Copies the photos of a backup made by PhoneBackup onto a phone, usually a different one, into the
// folders they came from. Nothing on the phone is overwritten.
public sealed class PhotoRestore(IDeviceService device)
{
    private static readonly string[] MediaFolders = ["DCIM", "Pictures"];

    // Each push is one adb process; this many paths keeps its command line far below Windows' 32K limit.
    private const int PushBatch = 60;

    // Android misbehaves when its storage is completely full.
    private const long KeepFreeBytes = 300L * 1024 * 1024;

    private sealed record PlannedPhoto(string Local, string RemoteFolder, string Name, long Bytes)
    {
        public string Remote => $"{RemoteFolder}/{Name}";
        public bool IsRenamed => Name != Path.GetFileName(Local);
    }

    // The user may pick a phone's own folder or the one that holds every phone's backup.
    public static string FindBackupFolder(string picked)
    {
        if (HasMedia(picked))
            return picked;

        var phones = Directory.GetDirectories(picked).Where(HasMedia).ToList();
        return phones.Count switch
        {
            1 => phones[0],
            0 => throw new DirectoryNotFoundException("That folder has no backed-up photos (no DCIM or Pictures folder inside)."),
            _ => throw new IOException("That folder holds backups of several phones. Choose the folder of one phone inside it.")
        };

        static bool HasMedia(string folder) => MediaFolders.Any(m => Directory.Exists(Path.Combine(folder, m)));
    }

    public async Task<PhotoRestoreResult> RunAsync(string serial, string backupFolder,
        IProgress<BackupProgress>? progress = null, CancellationToken ct = default)
    {
        progress?.Report(new BackupProgress("Comparing photos with the phone", 0, 1));
        var (planned, alreadyThere) = Plan(backupFolder, await ListPhoneAsync(serial, ct));
        if (planned.Count == 0)
            return new PhotoRestoreResult([], alreadyThere, 0, null, false);

        var needed = planned.Sum(p => p.Bytes);
        if ((await device.GetStorageAsync(serial, ct)).FreeBytes is { } free && free - KeepFreeBytes < needed)
            throw new IOException($"The photos need {Megabytes(needed)} MB, but the phone has only {Megabytes(free)} MB free. Nothing was copied.");

        var staging = Path.Combine(Path.GetTempPath(), $"iconoclast-restore-{Guid.NewGuid():N}");
        var attempted = new List<PlannedPhoto>();
        string? error = null;
        var stopped = false;
        try
        {
            foreach (var folder in planned.GroupBy(p => p.RemoteFolder))
                foreach (var batch in folder.Chunk(PushBatch))
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new BackupProgress("Copying photos to the phone", attempted.Count, planned.Count));
                    attempted.AddRange(batch);
                    await device.PushFilesAsync(serial, batch.Select(p => SourceOf(p, staging)).ToList(), folder.Key, ct);
                }
            progress?.Report(new BackupProgress("Checking the copies", 0, 1));
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }

        // Not cancellable: what did arrive has to be known, or it could not be undone.
        var added = await ConfirmAsync(serial, attempted);
        if (error is null && !stopped && added.Count < planned.Count)
            error = $"{planned.Count - added.Count} photos did not arrive whole.";
        return new PhotoRestoreResult(added, alreadyThere, planned.Count, error, stopped);
    }

    private static (List<PlannedPhoto> Planned, int AlreadyThere) Plan(string backupFolder, IEnumerable<RemoteFileStat> onPhone)
    {
        // Android's shared storage ignores case, so IMG.JPG would overwrite img.jpg.
        var taken = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in onPhone)
            taken[file.Path] = file.Bytes;

        var planned = new List<PlannedPhoto>();
        var alreadyThere = 0;
        foreach (var file in BackedUpFiles(backupFolder))
        {
            var folder = "/sdcard/" + Path.GetRelativePath(backupFolder, file.DirectoryName!).Replace(Path.DirectorySeparatorChar, '/');
            // Two phones both name photos DSC_0001.jpg; the newcomer gets a number instead.
            var name = file.Name;
            for (var n = 2; taken.TryGetValue($"{folder}/{name}", out var size) && size != file.Length; n++)
                name = $"{Path.GetFileNameWithoutExtension(file.Name)} ({n}){file.Extension}";

            if (taken.TryAdd($"{folder}/{name}", file.Length))
                planned.Add(new PlannedPhoto(file.FullName, folder, name, file.Length));
            else
                alreadyThere++;
        }
        return (planned, alreadyThere);
    }

    // Hidden and system files are Windows' own (desktop.ini, Thumbs.db); links could lead anywhere on the PC.
    private static IEnumerable<FileInfo> BackedUpFiles(string backupFolder)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
        };
        return MediaFolders
            .Select(m => new DirectoryInfo(Path.Combine(backupFolder, m)))
            .Where(d => d.Exists)
            .SelectMany(d => d.EnumerateFiles("*", options))
            .Where(f => !f.Name.StartsWith('.'));
    }

    // One adb push sends many files but cannot rename them, so a renamed photo is copied under its new name first.
    private static string SourceOf(PlannedPhoto photo, string staging)
    {
        if (!photo.IsRenamed)
            return photo.Local;
        var folder = Path.Combine(staging, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, photo.Name);
        File.Copy(photo.Local, copy);
        return copy;
    }

    private async Task<IReadOnlyList<RestoredPhoto>> ConfirmAsync(string serial, IReadOnlyList<PlannedPhoto> attempted)
    {
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in await ListPhoneAsync(serial, CancellationToken.None))
            sizes[file.Path] = file.Bytes;

        var added = new List<RestoredPhoto>();
        foreach (var photo in attempted)
        {
            if (!sizes.TryGetValue(photo.Remote, out var size))
                continue;
            if (size == photo.Bytes)
                added.Add(new RestoredPhoto(photo.Remote, photo.Local, photo.Bytes));
            else
                // Cut off mid-transfer. The name was free before the copy, so this is never the user's file.
                await device.DeleteAsync(serial, photo.Remote, isDirectory: false, CancellationToken.None);
        }
        return added;
    }

    private async Task<List<RemoteFileStat>> ListPhoneAsync(string serial, CancellationToken ct)
    {
        var files = new List<RemoteFileStat>();
        foreach (var media in MediaFolders)
            files.AddRange(await device.ListFilesAsync(serial, $"/sdcard/{media}", ct));
        return files;
    }

    private static long Megabytes(long bytes) => bytes / (1024 * 1024);
}
