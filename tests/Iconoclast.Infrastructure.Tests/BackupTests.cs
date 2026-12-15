using Iconoclast.Application.Backup;
using Iconoclast.Domain.Applications;
using Iconoclast.Infrastructure.Demo;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class BackupTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "iconoclast-backup-root");

    [Fact]
    public void LocalPathFor_MirrorsSharedStorageAndCleansNames()
    {
        var local = PhoneBackup.LocalPathFor(Root, "/sdcard/DCIM/Camera/IMG:01?.jpg");

        Assert.Equal(Path.Combine(Path.GetFullPath(Root), "DCIM", "Camera", "IMG_01_.jpg"), local);
    }

    [Theory]
    [InlineData("/sdcard/DCIM/../../Windows/evil.dll")]
    [InlineData("/sdcard/DCIM/..\\..\\evil.dll")]
    [InlineData("/data/data/com.app/secret")]
    [InlineData("/sdcard/")]
    public void LocalPathFor_RefusesPathsThatLeaveTheBackupFolder(string remote)
    {
        var local = PhoneBackup.LocalPathFor(Root, remote);

        Assert.True(local is null || local.StartsWith(Path.GetFullPath(Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            $"{remote} mapped to {local}");
        Assert.DoesNotContain("..", (local ?? "").Split(Path.DirectorySeparatorChar));
    }

    [Fact]
    public async Task RunAsync_WritesContactsTextsAndAppListIntoThePhonesFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "iconoclast-backup-" + Guid.NewGuid().ToString("N"));
        try
        {
            var backup = new PhoneBackup(new DemoDeviceService());
            InstalledApp[] apps = [new() { PackageName = "com.example", Label = "Example", Type = AppType.User }];

            var result = await backup.RunAsync("demo-1", "Pixel 7", apps, root, new BackupOptions(Photos: true));

            Assert.Equal(Path.Combine(root, "Pixel 7 (demo-1)"), result.Folder);
            var names = Directory.GetFiles(result.Folder).Select(Path.GetFileName).ToList();
            Assert.Contains(names, n => n!.StartsWith("contacts ", StringComparison.Ordinal) && n.EndsWith(".vcf", StringComparison.Ordinal));
            Assert.Contains(names, n => n!.StartsWith("texts ", StringComparison.Ordinal));
            Assert.Contains("com.example", await File.ReadAllTextAsync(Directory.GetFiles(result.Folder, "apps *.json").Single()));
            Assert.Equal(54, result.FilesCopied);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
}
