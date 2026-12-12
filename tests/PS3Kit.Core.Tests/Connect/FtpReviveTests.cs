using PS3Kit.Core.Connect;
using PS3Kit.Core.Tests.Queue;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Connect;

public class FtpReviveTests
{
    private readonly FakeClock _clock = new();

    [Fact]
    public async Task AsksWebManToStartFtp_AndSeesThePortOpen()
    {
        var web = new FakeWebMan(_clock);
        var checks = 0;
        var ok = await FtpRevive.TryAsync(web, () => Task.FromResult(++checks >= 2), d => _clock.Delay(d, default), default);

        Assert.True(ok);
        Assert.Equal([FtpRevive.StartCommand], web.Gets);
        Assert.Equal(2, checks);
    }

    [Fact]
    public async Task PortStaysClosed_GivesUpAfterAFewChecks()
    {
        var web = new FakeWebMan(_clock);
        var checks = 0;
        var ok = await FtpRevive.TryAsync(web, () => { checks++; return Task.FromResult(false); }, d => _clock.Delay(d, default), default);

        Assert.False(ok);
        Assert.Equal(FtpRevive.Checks, checks);
    }

    [Fact]
    public async Task WebManRefuses_NoCheckAtAll()
    {
        var web = new FakeWebMan(_clock) { GetAnswer = _ => throw new WebManUnreachableException("webMAN respondeu 403", statusCode: 403) };
        var checks = 0;
        var ok = await FtpRevive.TryAsync(web, () => { checks++; return Task.FromResult(true); }, d => _clock.Delay(d, default), default);

        Assert.False(ok);
        Assert.Equal(0, checks);
    }

    [Fact]
    public void ReducedEdition_GivesItsOwnHint_OnlyWhenWebManAnswers()
    {
        var hints = ConnectionDiagnoser.Diagnose(new DiagnosisInput(null, [], true, true, true, null, ReducedEdition: true));
        Assert.Equal([Hint.WebManReduced], hints);
        Assert.DoesNotContain(Hint.WebManReduced, ConnectionDiagnoser.Diagnose(new DiagnosisInput(null, [], true, false, false, null, ReducedEdition: true)));
    }
}
