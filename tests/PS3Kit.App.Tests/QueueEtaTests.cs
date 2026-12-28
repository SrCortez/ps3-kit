using PS3Kit.App.Progress;

namespace PS3Kit.App.Tests;

public class QueueEtaTests
{
    private const long Gb = 1024L * 1024 * 1024;
    private const long Mb = 1024L * 1024;
    private TimeSpan _now = TimeSpan.Zero;

    private QueueEta Make(params (long Bytes, bool Installs)[] parts) => new(() => _now, parts);

    /// <summary>Sends part <paramref name="index"/> from <paramref name="from"/> to <paramref name="to"/> at 10 MB/s, one report per second.</summary>
    private void Send(QueueEta eta, int index, long from, long to)
    {
        eta.SendStarted(index);
        eta.SendProgress(index, from);
        for (var sent = from; sent < to;)
        {
            var step = Math.Min(10 * Mb, to - sent);
            _now += TimeSpan.FromSeconds((double)step / (10 * Mb));   // a shorter last step keeps the pace exact
            sent += step;
            eta.SendProgress(index, sent);
        }
    }

    [Fact]
    public void Remaining_CountsSendOfAllParts_AndInstallOfEach()
    {
        var eta = Make((4 * Gb, true), (4 * Gb, true));
        Send(eta, 0, 0, 1 * Gb);

        // Left: 7 GB at 10 MB/s (716,8 s) plus two installs of 4 GB at the starting figure (215 s per GB).
        var expected = 7 * 1024 / 10.0 + 2 * 4 * QueueEta.DefaultInstallSecondsPerGb;
        Assert.Equal(expected, eta.Remaining!.Value.TotalSeconds, 0);
    }

    [Fact]
    public void Remaining_UnknownBeforeSpeedIsMeasured()
    {
        var eta = Make((4 * Gb, true));
        eta.SendStarted(0);
        eta.SendProgress(0, 0);
        Assert.Null(eta.Remaining);
    }

    [Fact]
    public void InstallTime_DoesNotLowerSendSpeed_AndIsLearned()
    {
        var eta = Make((4 * Gb, true), (4 * Gb, true));
        Send(eta, 0, 0, 4 * Gb);
        eta.InstallStarted(0);
        _now += TimeSpan.FromSeconds(400);   // this PS3 installs 4 GB in 400 s
        eta.PartEnded(0);

        eta.SendStarted(1);
        eta.SendProgress(1, 0);
        // Left: 4 GB at the same 10 MB/s (409,6 s) plus one install at the measured pace (400 s).
        Assert.Equal(409.6 + 400, eta.Remaining!.Value.TotalSeconds, 0);
    }

    [Fact]
    public void DuringInstall_CountsDown()
    {
        var eta = Make((4 * Gb, true));
        Send(eta, 0, 0, 4 * Gb);
        eta.InstallStarted(0);
        var atStart = eta.Remaining!.Value;
        _now += TimeSpan.FromSeconds(100);
        Assert.Equal(atStart.TotalSeconds - 100, eta.Remaining!.Value.TotalSeconds, 0);

        _now += TimeSpan.FromHours(1);   // longer than estimated: nothing is promised, instead of "about 1 s" for minutes
        Assert.Null(eta.Remaining);
    }

    [Fact]
    public void ResumedSend_DoesNotCountWhatWasAlreadyThere()
    {
        var eta = Make((4 * Gb, false));
        Send(eta, 0, 3 * Gb, 3 * Gb + 100 * Mb);   // resumed at 3 GB: 100 MB in 10 s

        // Left: 924 MB at 10 MB/s; a theme or ISO has no install.
        Assert.Equal(92.4, eta.Remaining!.Value.TotalSeconds, 0);
    }

    [Fact]
    public void FailedPart_LeavesTheCount()
    {
        var eta = Make((4 * Gb, true), (4 * Gb, true), (1 * Gb, true));
        Send(eta, 0, 0, 1 * Gb);
        eta.PartEnded(0);   // failed mid-send
        eta.PartEnded(1);   // same game: dropped with it

        Assert.Equal(1024 / 10.0 + QueueEta.DefaultInstallSecondsPerGb, eta.Remaining!.Value.TotalSeconds, 0);
    }

    [Fact]
    public void SmallPackage_UsesFixedInstallTime()
    {
        var eta = Make((100 * Mb, true));
        Send(eta, 0, 0, 100 * Mb);
        eta.InstallStarted(0);
        Assert.Equal(QueueEta.SmallInstall, eta.Remaining!.Value);
    }

    [Fact]
    public void SparseReports_ASpeedThatIsFalling_IsNotStable()
    {
        var now = TimeSpan.Zero;
        var eta = new ProgressEta(() => now);
        eta.Report(0, 1000 * Mb);
        for (var i = 1; i <= 5; i++) { now += TimeSpan.FromSeconds(3); eta.Report(i * 30 * Mb, 1000 * Mb); }
        Assert.Equal(85, eta.Remaining!.Value.TotalSeconds, 0);   // 850 MB at 10 MB/s: reports 3 s apart are enough
        now += TimeSpan.FromSeconds(3);
        eta.Report(150 * Mb, 1000 * Mb);   // nothing went out
        Assert.Null(eta.Remaining);
    }

    [Fact]
    public void Restart_WaitsAgainBeforePromising()
    {
        var now = TimeSpan.Zero;
        var eta = new ProgressEta(() => now);
        for (var i = 0; i <= 10; i++) { eta.Report(i * 10 * Mb, 1000 * Mb); now += TimeSpan.FromSeconds(1); }
        Assert.NotNull(eta.Remaining);
        eta.Report(0, 1000 * Mb);
        now += TimeSpan.FromSeconds(1); eta.Report(10 * Mb, 1000 * Mb);
        now += TimeSpan.FromSeconds(1); eta.Report(20 * Mb, 1000 * Mb);
        Assert.Null(eta.Remaining);
        now += TimeSpan.FromSeconds(1); eta.Report(30 * Mb, 1000 * Mb);
        Assert.Equal(97, eta.Remaining!.Value.TotalSeconds, 0);
    }

    [Fact]
    public void StalledSend_SpeedDecaysToAlmostNothing_NoPromiseInsteadOfOverflow()
    {
        var now = TimeSpan.Zero;
        var eta = new ProgressEta(() => now);
        eta.Report(0, 4_000_000_000);
        now += TimeSpan.FromSeconds(1);
        eta.Report(10_000_000, 4_000_000_000);
        for (var i = 0; i < 100; i++)   // five minutes with nothing going
        {
            now += TimeSpan.FromSeconds(3);
            eta.Report(10_000_000, 4_000_000_000);
        }
        Assert.Null(eta.Remaining);
    }
}
