using PS3Kit.App.Errors;

namespace PS3Kit.App.Tests;

public sealed class SendLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-sendlog-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { } }

    [Fact]
    public void Line_HasSizeTimesSpeedAndResult()
    {
        var when = new DateTimeOffset(2026, 12, 11, 23, 30, 0, TimeSpan.FromHours(-3));
        var line = SendLog.Line(when, new SendLogEntry("1 - Jogo.pkg", 4000L * 1048576, 280, 14.2857 * 1048576, 840, "Done"));
        Assert.Equal("2026-12-11T23:30:00-03:00 | 1 - Jogo.pkg | 4000.0 MB | envio 280 s (14.29 MB/s) | instalacao 840 s | Done", line);
    }

    [Fact]
    public void Line_PartThatNeverStarted_HasDashes()
    {
        var line = SendLog.Line(DateTimeOffset.UnixEpoch, new SendLogEntry("tema.p3t", 1048576, null, null, null, "Failed"));
        Assert.EndsWith("| tema.p3t | 1.0 MB | envio - | instalacao - | Failed", line);
    }

    [Fact]
    public void Write_AppendsOneLinePerPart()
    {
        var log = new SendLog(_dir);
        log.Write(new SendLogEntry("a.pkg", 1, 1, 1, null, "Done"));
        log.Write(new SendLogEntry("b.pkg", 1, 1, 1, null, "Done"));
        Assert.Equal(2, File.ReadAllLines(log.Path).Length);
    }
}
