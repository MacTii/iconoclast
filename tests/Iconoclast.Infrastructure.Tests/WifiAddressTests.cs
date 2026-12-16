using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class WifiAddressTests
{
    [Theory]
    [InlineData("192.168.0.12", 5555, "192.168.0.12:5555")]
    [InlineData(" 192.168.0.12:41523 ", 5555, "192.168.0.12:41523")]
    [InlineData("pixel.lan:5555", 5555, "pixel.lan:5555")]
    [InlineData("192.168.0.12", null, null)]
    [InlineData("192.168.0.12:99999", 5555, null)]
    [InlineData("192.168.0.12; reboot", 5555, null)]
    [InlineData("", 5555, null)]
    public void Normalize_AcceptsAnAddressWithOrWithoutPort(string text, int? defaultPort, string? expected) =>
        Assert.Equal(expected, WifiAddress.Normalize(text, defaultPort));

    [Theory]
    [InlineData("connected to 192.168.1.50:5555", true)]
    [InlineData("already connected to 192.168.1.50:5555", true)]
    [InlineData("failed to connect to '192.168.1.50:5555': Connection refused", false)]
    [InlineData("cannot connect to 192.168.1.50:5555: Próba połączenia nie powiodła się (10060)", false)]
    public void IsConnected_ReadsAdbsStatusLine(string output, bool expected) =>
        Assert.Equal(expected, WifiAddress.IsConnected(output));

    [Fact]
    public void FindConnectService_PicksThePairedPhonesConnectPort()
    {
        const string output = """
            List of discovered mdns services
            adb-RZ8T0000DEMO-abc123	_adb-tls-pairing._tcp	192.168.1.50:37099
            adb-RZ8T0000DEMO-abc123	_adb-tls-connect._tcp	192.168.1.50:41523
            adb-OTHER-def456	_adb-tls-connect._tcp	192.168.0.110:39001
            """;

        Assert.Equal("192.168.1.50:41523", WifiAddress.FindConnectService(output, "192.168.1.50"));
        Assert.Null(WifiAddress.FindConnectService(output, "192.168.0.7"));
        Assert.Equal("192.168.1.50:41523", WifiAddress.FindConnectService(output.ReplaceLineEndings("\r\n"), "192.168.1.50"));
    }
}
