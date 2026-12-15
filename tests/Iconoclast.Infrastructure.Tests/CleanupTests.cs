using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class CleanupTests
{
    [Fact]
    public void ParseDu_ReadsKilobytesAndPathsWithSpaces()
    {
        var folders = AndroidOutputParser.ParseDu("711588\t/sdcard/\n83700\t/sdcard/My Files\n\n");

        Assert.Equal(2, folders.Count);
        Assert.Equal(("/sdcard/My Files", 83700L * 1024), (folders[1].Path, folders[1].Bytes));
        Assert.Equal("My Files", folders[1].Name);
    }

    [Fact]
    public void ParseStatLines_KeepsPipesInFileNames()
    {
        var files = AndroidOutputParser.ParseStatLines("24022623|1483296337|/sdcard/Movies/a|b.mp4\r\ngarbage\n");

        var file = Assert.Single(files);
        Assert.Equal("/sdcard/Movies/a|b.mp4", file.Path);
        Assert.Equal(24022623, file.Bytes);
        Assert.Equal(2017, file.Modified.Year);
    }
}
