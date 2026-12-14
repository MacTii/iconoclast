using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class ShellTests
{
    [Theory]
    [InlineData("/sdcard/a b.txt", "'/sdcard/a b.txt'")]
    [InlineData("/sdcard/$(reboot)", "'/sdcard/$(reboot)'")]
    [InlineData("/sdcard/`id`", "'/sdcard/`id`'")]
    [InlineData("/sdcard/it's", @"'/sdcard/it'\''s'")]
    public void Quote_MakesTheValueLiteral(string value, string expected)
    {
        Assert.Equal(expected, Shell.Quote(value));
    }

    [Theory]
    [InlineData("com.android.chrome")]
    [InlineData("android")]
    [InlineData("com.lge.app_1")]
    public void Package_AcceptsRealPackageNames(string name)
    {
        Assert.Equal(name, Shell.Package(name));
    }

    [Theory]
    [InlineData("com.foo; reboot")]
    [InlineData("com.foo && rm -rf /sdcard")]
    [InlineData("$(id)")]
    [InlineData("../etc")]
    [InlineData("")]
    public void Package_RejectsAnythingThatCouldReachTheShell(string name)
    {
        Assert.Throws<ArgumentException>(() => Shell.Package(name));
    }
}
