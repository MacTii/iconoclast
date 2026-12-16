using Iconoclast.Application.Services;
using Iconoclast.Domain.Changes;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class DeleteFilesTests
{
    private const string Serial = "demo-1";
    private const string Camera = "/sdcard/DCIM/Camera";

    [Fact]
    public async Task Deleted_photos_are_kept_on_the_pc_and_undo_puts_them_back()
    {
        var root = Path.Combine(Path.GetTempPath(), $"iconoclast-delete-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var manager = new DeviceManager(new DemoDeviceService(), new SqliteChangeLog(Path.Combine(root, "changes.db")),
                new EmbeddedPackageCatalog(), new LocalApkInspector(), Path.Combine(root, "removed-apps"), Path.Combine(root, "deleted"));
            var before = await manager.ListFolderFilesAsync(Serial, Camera);
            var victims = before.Take(2).ToList();

            var record = await manager.DeleteFilesAsync(Serial, victims);

            Assert.True(record.Succeeded, record.Detail);
            Assert.Equal(ChangeAction.DeleteFiles, record.Action);
            Assert.Equal(before.Count - 2, (await manager.ListFolderFilesAsync(Serial, Camera)).Count);
            Assert.Equal(2, Directory.GetFiles(record.Target!, "*.jpg", SearchOption.AllDirectories).Length);

            await manager.UndoAsync(record.DeviceSerial, record);

            var after = await manager.ListFolderFilesAsync(Serial, Camera);
            Assert.Equal(before.Select(f => f.Path).Order(), after.Select(f => f.Path).Order());
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
