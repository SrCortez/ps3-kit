using System.Net;
using PS3Kit.Core.Connect;

namespace PS3Kit.Core.Tests.Connect;

public class ConnectionDiagnoserTests
{
    private static readonly IPAddress[] Local = { IPAddress.Parse("192.168.1.20") };

    private static DiagnosisInput In(string? typed = "192.168.1.50", bool ping = true, bool http = true, bool ftp = true, double? mbps = null)
        => new(typed, Local, ping, http, ftp, mbps);

    [Fact]
    public void AllGood_NoHints() => Assert.Empty(ConnectionDiagnoser.Diagnose(In(mbps: 12)));

    [Fact]
    public void TypedIpOutsideEverySubnet_WrongSubnet()
        => Assert.Equal(new[] { Hint.WrongSubnet }, ConnectionDiagnoser.Diagnose(In(typed: "192.168.0.50", ping: false, http: false, ftp: false)));

    [Fact]
    public void TypedIpInAnyNicSubnet_NotWrong()
    {
        var two = new[] { IPAddress.Parse("10.0.0.5"), IPAddress.Parse("192.168.1.20") };
        Assert.DoesNotContain(Hint.WrongSubnet, ConnectionDiagnoser.Diagnose(new("10.0.0.9", two, true, true, true, null)));
    }

    [Fact]
    public void PingAndHttpFailOnSameSubnet_GuestAndWebManNotLoaded()
        => Assert.Equal(new[] { Hint.GuestOrIsolation, Hint.WebManNotLoaded }, ConnectionDiagnoser.Diagnose(In(ping: false, http: false, ftp: false)));

    [Fact]
    public void PingOkHttpFails_WebManNotLoaded()
        => Assert.Equal(new[] { Hint.WebManNotLoaded }, ConnectionDiagnoser.Diagnose(In(http: false, ftp: false)));

    [Fact]
    public void HttpOkFtpFails_FtpBlocked()
        => Assert.Equal(new[] { Hint.FtpBlocked }, ConnectionDiagnoser.Diagnose(In(ftp: false)));

    [Fact]
    public void SlowSpeed_Ps3WifiSlow() => Assert.Equal(new[] { Hint.Ps3WifiSlow }, ConnectionDiagnoser.Diagnose(In(mbps: 2.9)));

    [Fact]
    public void ExactlyThreeMBps_NotSlow() => Assert.Empty(ConnectionDiagnoser.Diagnose(In(mbps: 3)));

    [Fact]
    public void NoTypedIp_PingAndHttpFail_StillGuest()
        => Assert.Contains(Hint.GuestOrIsolation, ConnectionDiagnoser.Diagnose(In(typed: null, ping: false, http: false, ftp: false)));
}
