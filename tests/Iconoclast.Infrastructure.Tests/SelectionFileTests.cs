using Iconoclast.Application.Services;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class SelectionFileTests
{
    [Fact]
    public void RoundTrip_KeepsPackagesSorted()
    {
        var json = SelectionFile.Write(["com.lge.music", "com.facebook.katana"], "LGE LG-M250");

        Assert.Equal(["com.facebook.katana", "com.lge.music"], SelectionFile.Read(json));
        Assert.Contains("\"device\": \"LGE LG-M250\"", json);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"packages\":[\"com.a\"]}")]
    [InlineData("{\"format\":\"something-else\",\"version\":1,\"packages\":[]}")]
    public void Read_RejectsForeignFiles(string json)
    {
        Assert.Throws<FormatException>(() => SelectionFile.Read(json));
    }

    [Fact]
    public void Read_RejectsNewerVersions()
    {
        var ex = Assert.Throws<FormatException>(() =>
            SelectionFile.Read("{\"format\":\"iconoclast-selection\",\"version\":99,\"packages\":[]}"));

        Assert.Contains("newer", ex.Message);
    }
}
