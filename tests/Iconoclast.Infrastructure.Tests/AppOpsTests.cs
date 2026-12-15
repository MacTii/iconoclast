using Iconoclast.Domain.Applications;
using Iconoclast.Infrastructure.Android;
using Xunit;

namespace Iconoclast.Infrastructure.Tests;

public class AppOpsTests
{
    [Fact]
    public void ParseAppOps_ReadsTheOneLineFormatOfAndroid8()
    {
        var output = """
            Current AppOps Service state:
              Uid u0a12:
                COARSE_LOCATION: mode=0
                Package com.android.settings:
                  COARSE_LOCATION: mode=0; time=+957d7h17m19s247ms ago
                  FINE_LOCATION: mode=0; time=+2h3m4s5ms ago
                  WRITE_SETTINGS: mode=3; rejectTime=+3m29s34ms ago
                  RECORD_AUDIO: mode=0; time=+839d16h34m16s642ms ago
                  TOAST_WINDOW: mode=0; time=+1332d22h23m3s41ms ago; duration=+2s7ms
                  CAMERA: mode=1; rejectTime=+5m ago
            """;

        var uses = AndroidOutputParser.ParseAppOps(output)["com.android.settings"];

        Assert.Equal(new TimeSpan(0, 2, 3, 4, 5), uses[PrivacyCategory.Location]);
        Assert.Equal(839, (int)uses[PrivacyCategory.Microphone].TotalDays);
        Assert.False(uses.ContainsKey(PrivacyCategory.Camera));
        Assert.Equal(2, uses.Count);
    }

    [Fact]
    public void ParseAppOps_ReadsTheBlockFormatOfAndroid10AndLater()
    {
        var output = """
              Uid u0a200:
                state=top
                Package com.chat:
                  CAMERA (allow):
                    null=[
                      Access: [fg-s] 2026-12-15 10:00:00.123 (-1d2h3m4s5ms)
                      Access: [top-s] 2026-12-15 12:00:00.000 (-45m10s)
                    ]
                  RECORD_AUDIO (foreground):
                    Reject: [bg-s] 2026-12-15 11:00:00.000 (-2h)
                  READ_CONTACTS (allow):
                    Access: [fg-s] 2026-12-01 09:00:00.000 (-14d)
            """;

        var uses = AndroidOutputParser.ParseAppOps(output)["com.chat"];

        Assert.Equal(new TimeSpan(0, 0, 45, 10), uses[PrivacyCategory.Camera]);
        Assert.Equal(TimeSpan.FromDays(14), uses[PrivacyCategory.Contacts]);
        Assert.False(uses.ContainsKey(PrivacyCategory.Microphone));
    }
}
