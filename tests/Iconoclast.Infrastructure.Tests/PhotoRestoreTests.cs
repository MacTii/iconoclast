using Iconoclast.Application.Backup;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Changes;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public sealed class PhotoRestoreTests : IDisposable
{
    private const string Serial = "demo-1";
    private const string Camera = "/sdcard/DCIM/Camera";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"iconoclast-restore-test-{Guid.NewGuid():N}");
    private readonly DemoDeviceService _phone = new();
    private readonly DeviceManager _manager;

    public PhotoRestoreTests()
    {
        Directory.CreateDirectory(_root);
        _manager = new DeviceManager(_phone, new SqliteChangeLog(Path.Combine(_root, "changes.db")),
            new EmbeddedPackageCatalog(), new LocalApkInspector(), Path.Combine(_root, "removed-apps"), Path.Combine(_root, "deleted"));
    }

    private string Backup => Path.Combine(_root, "Old phone (1)");

    private string AddToBackup(string relative, long bytes)
    {
        var path = Path.Combine(Backup, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        file.SetLength(bytes);
        return path;
    }

    private async Task<Dictionary<string, long>> OnPhoneAsync() =>
        (await _phone.ListFilesAsync(Serial, "/sdcard/DCIM")).ToDictionary(f => f.Path, f => f.Bytes);

    [Fact]
    public async Task Copies_new_photos_once_and_undo_removes_only_those()
    {
        AddToBackup("DCIM/Camera/DSC_0001.jpg", 100);
        AddToBackup("DCIM/Trip/DSC_0002.jpg", 200);
        AddToBackup("contacts 2026-01-01.vcf", 10);
        var before = await OnPhoneAsync();

        var (result, record) = await _manager.RestorePhotosAsync(Serial, Backup);

        Assert.Null(result.Error);
        Assert.Equal(2, result.Added.Count);
        var after = await OnPhoneAsync();
        Assert.Equal(100, after[$"{Camera}/DSC_0001.jpg"]);
        Assert.Equal(200, after["/sdcard/DCIM/Trip/DSC_0002.jpg"]);

        var (again, secondRecord) = await _manager.RestorePhotosAsync(Serial, Backup);
        Assert.Equal((0, 2), (again.Planned, again.AlreadyThere));
        Assert.Null(secondRecord);

        Assert.True(record!.Action.IsReversible());
        await _manager.UndoAsync(Serial, record);
        Assert.Equal(before.Keys.Order(), (await OnPhoneAsync()).Keys.Order());
    }

    [Fact]
    public async Task A_different_photo_with_the_same_name_is_numbered_not_overwritten()
    {
        var (existing, size) = (await OnPhoneAsync()).First();
        var name = Path.GetFileNameWithoutExtension(existing);
        // Shared storage ignores case, so this is still the same name to the phone.
        AddToBackup($"DCIM/Camera/{name.ToLowerInvariant()}.jpg", 123);

        var (result, _) = await _manager.RestorePhotosAsync(Serial, Backup);

        Assert.Equal($"{Camera}/{name.ToLowerInvariant()} (2).jpg", Assert.Single(result.Added).Remote);
        Assert.Equal(size, (await OnPhoneAsync())[existing]);
        Assert.Equal(0, (await _manager.RestorePhotosAsync(Serial, Backup)).Result.Planned);
    }

    [Fact]
    public async Task Undo_deletes_nothing_once_the_backup_is_gone()
    {
        AddToBackup("DCIM/Camera/DSC_0001.jpg", 100);
        var kept = AddToBackup("DCIM/Camera/DSC_0002.jpg", 100);
        var (_, record) = await _manager.RestorePhotosAsync(Serial, Backup);
        File.Delete(kept);

        await Assert.ThrowsAsync<IOException>(() => _manager.UndoAsync(Serial, record!));

        Assert.Contains($"{Camera}/DSC_0001.jpg", (await OnPhoneAsync()).Keys);
    }

    [Fact]
    public async Task Refuses_before_copying_when_the_phone_has_no_room()
    {
        var path = AddToBackup("DCIM/Camera/huge.mp4", 0);
        // Sparse, so the test does not write 43 GB (the demo phone has 42 GB free).
        System.Diagnostics.Process.Start("fsutil", ["sparse", "setflag", path])!.WaitForExit();
        using (var file = File.OpenWrite(path))
            file.SetLength(43L * 1024 * 1024 * 1024);

        await Assert.ThrowsAsync<IOException>(() => _manager.RestorePhotosAsync(Serial, Backup));

        Assert.DoesNotContain($"{Camera}/huge.mp4", (await OnPhoneAsync()).Keys);
    }

    [Fact]
    public void FindBackupFolder_accepts_the_parent_only_when_it_holds_one_phone()
    {
        AddToBackup("DCIM/Camera/a.jpg", 1);
        Assert.Equal(Backup, PhotoRestore.FindBackupFolder(Backup));
        Assert.Equal(Backup, PhotoRestore.FindBackupFolder(_root));

        Directory.CreateDirectory(Path.Combine(_root, "Other phone (2)", "Pictures"));
        Assert.Throws<IOException>(() => PhotoRestore.FindBackupFolder(_root));
        Assert.Throws<DirectoryNotFoundException>(() => PhotoRestore.FindBackupFolder(Path.Combine(Backup, "DCIM", "Camera")));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }
}
