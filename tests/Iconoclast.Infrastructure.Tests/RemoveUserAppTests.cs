using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

// A removed user app loses its APK on the phone, so undo depends on the copy kept on the PC.
public class RemoveUserAppTests
{
    private const string Serial = "demo-1";

    private static async Task WithManagerAsync(Func<DeviceManager, string, Task> test)
    {
        var root = Path.Combine(Path.GetTempPath(), $"iconoclast-remove-{Guid.NewGuid():N}");
        var db = Path.Combine(root, "changes.db");
        Directory.CreateDirectory(root);
        try
        {
            var manager = new DeviceManager(new DemoDeviceService(), new SqliteChangeLog(db),
                new EmbeddedPackageCatalog(), new LocalApkInspector(), Path.Combine(root, "removed-apps"));
            await test(manager, root);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<InstalledApp> AppAsync(DeviceManager manager, string package) =>
        (await manager.GetAppsAsync(Serial)).Single(a => a.PackageName == package);

    [Fact]
    public Task Removing_a_user_app_keeps_a_copy_and_undo_installs_it() => WithManagerAsync(async (manager, root) =>
    {
        var record = await manager.ApplyAsync(Serial, await AppAsync(manager, "com.facebook.katana"), ChangeAction.UninstallForUser);

        Assert.True(record.Succeeded);
        Assert.StartsWith(Path.Combine(root, "removed-apps"), record.Target);
        Assert.True(File.Exists(Path.Combine(record.Target!, "base.apk")));
        Assert.Equal(AppState.UninstalledForUser, (await AppAsync(manager, "com.facebook.katana")).State);

        await manager.UndoAsync(record.DeviceSerial, record);
        Assert.Equal(AppState.Enabled, (await AppAsync(manager, "com.facebook.katana")).State);
    });

    [Fact]
    public Task Restore_uses_the_newest_copy_of_a_removed_user_app() => WithManagerAsync(async (manager, _) =>
    {
        var removed = await manager.ApplyAsync(Serial, await AppAsync(manager, "com.whatsapp"), ChangeAction.UninstallForUser);

        var restored = await manager.ApplyAsync(Serial, await AppAsync(manager, "com.whatsapp"), ChangeAction.Reinstall);

        Assert.True(restored.Succeeded);
        Assert.Equal(removed.Target, restored.Target);
    });

    [Fact]
    public Task A_system_app_is_removed_without_a_copy() => WithManagerAsync(async (manager, root) =>
    {
        var record = await manager.ApplyAsync(Serial, await AppAsync(manager, "com.miui.analytics"), ChangeAction.UninstallForUser);

        Assert.True(record.Succeeded);
        Assert.Null(record.Target);
        Assert.False(Directory.Exists(Path.Combine(root, "removed-apps")));
    });
}
