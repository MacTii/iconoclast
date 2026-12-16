using Iconoclast.Application.Ios;
using Iconoclast.Infrastructure.Adb;
using Iconoclast.Infrastructure.Ios;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public sealed class ToolUpdateTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "iconoclast-test-" + Guid.NewGuid().ToString("N"));

    public ToolUpdateTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Scrcpy_IsCurrentOnlyWithTheRecordedPinnedVersion()
    {
        Assert.False(ScrcpyInstaller.IsCurrent(_root));

        File.WriteAllText(Path.Combine(_root, "version.txt"), "5.0");
        Assert.False(ScrcpyInstaller.IsCurrent(_root));

        File.WriteAllText(Path.Combine(_root, "version.txt"), new ScrcpyInstaller().Version + "\n");
        Assert.True(ScrcpyInstaller.IsCurrent(_root));
    }

    [Theory]
    [InlineData(null, IosSetupParts.Library)]
    [InlineData("11.0.0", IosSetupParts.LibraryUpdate)]
    [InlineData(PyMobileDeviceService.LibraryVersion, IosSetupParts.None)]
    public void IosLibrary_IsCheckedAgainstThePinnedVersion(string? installed, IosSetupParts expected)
    {
        if (installed is not null)
        {
            var sitePackages = Path.Combine(_root, "venv", "Lib", "site-packages");
            Directory.CreateDirectory(Path.Combine(_root, "venv", "Scripts"));
            File.WriteAllText(Path.Combine(_root, "venv", "Scripts", "python.exe"), "");
            Directory.CreateDirectory(Path.Combine(sitePackages, "pymobiledevice3"));
            Directory.CreateDirectory(Path.Combine(sitePackages, $"pymobiledevice3-{installed}.dist-info"));
        }

        // The Apple driver depends on the machine running the test, so only the library part is compared.
        var library = new PyMobileDeviceService(_root).MissingParts & ~IosSetupParts.AppleDriver;
        Assert.Equal(expected, library);
    }
}
