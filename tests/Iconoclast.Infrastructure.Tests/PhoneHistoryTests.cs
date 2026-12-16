using System.Reflection;
using Iconoclast.Application.Abstractions;
using Iconoclast.Application.Services;
using Iconoclast.Domain.Applications;
using Iconoclast.Domain.Changes;
using Iconoclast.Infrastructure.Android;
using Iconoclast.Infrastructure.Catalog;
using Iconoclast.Infrastructure.Demo;
using Iconoclast.Infrastructure.Persistence;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

// One phone reached over USB and then over Wi-Fi has two adb serials but must keep one history.
public class PhoneHistoryTests
{
    private const string Usb = "RZ8T0000DEMO";
    private const string Wifi = "192.168.0.5:5555";

    // The demo phone, but reporting the same hardware serial on both connections.
    public class SamePhoneProxy : DispatchProxy
    {
        internal IDeviceService Inner { get; set; } = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == nameof(IDeviceService.GetHardwareSerialAsync)
                ? Task.FromResult<string?>(Usb)
                : method.Invoke(Inner, args);
    }

    [Fact]
    public async Task A_change_made_over_wifi_shows_and_undoes_over_usb()
    {
        var root = Path.Combine(Path.GetTempPath(), $"iconoclast-history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var device = DispatchProxy.Create<IDeviceService, SamePhoneProxy>();
            ((SamePhoneProxy)(object)device).Inner = new DemoDeviceService();
            var manager = new DeviceManager(device, new SqliteChangeLog(Path.Combine(root, "changes.db")),
                new EmbeddedPackageCatalog(), new LocalApkInspector(), Path.Combine(root, "removed-apps"));
            var app = (await manager.GetAppsAsync(Wifi)).Single(a => a.PackageName == "com.netflix.mediaclient");

            var record = await manager.ApplyAsync(Wifi, app, ChangeAction.Disable);
            var overUsb = await manager.GetHistoryAsync(Usb);

            Assert.Equal(Usb, record.DeviceSerial);
            Assert.Equal(record.Id, Assert.Single(overUsb).Id);

            await manager.UndoAsync(Usb, overUsb[0]);
            Assert.Equal(AppState.Enabled, (await manager.GetAppsAsync(Usb)).Single(a => a.PackageName == app.PackageName).State);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(root, recursive: true);
        }
    }
}
