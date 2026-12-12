using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;

namespace PS3Kit.App.Tests;

/// <summary>What happens on the PS3 when the queue ends: the notice on the TV and turning it off.</summary>
[Collection(SharedRecords.Name)]
public sealed class QueueEndTests : IDisposable
{
    private const long Gb = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-end-" + Guid.NewGuid().ToString("N"));
    private readonly SynchronizationContext? _saved = SynchronizationContext.Current;
    private readonly FakeNetwork _net = new();

    public QueueEndTests()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        Directory.CreateDirectory(_dir);
        _net.Web.Finishes = true;
        PS3Kit.App.Errors.SendLog.UseFolderForTests(_dir);
        PS3Kit.App.Errors.ErrorLog.UseFolderForTests(_dir);
    }

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(_saved);
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private QueueViewModel Make()
    {
        var queue = new QueueViewModel(_net, new SentRegistry(Path.Combine(_dir, "enviados.json")), new FakeDialogs(), new NoTaskbar(), new AwakeCounter().Start);
        queue.Attach(_net.Session);
        return queue;
    }

    private static QueueItem Pkg(string title, int part = 1) =>
        new($@"C:\fila\{part} - {title}.pkg", ItemKind.Package, "KEY-" + title, title, part, 2 * Gb, ItemClassifier.PackageDir);

    private static QueueItem Stuck(string title) => Pkg(title + " Travado");

    [Fact]
    public async Task TwoGames_NoticePerGameExceptTheLast_ThenQueueNoticeAndBeep()
    {
        var queue = Make();
        queue.AddItems([Pkg("Primeiro Jogo"), Pkg("Segundo")]);

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Equal(
            ["/popup.ps3/PS3 Kit: Primeiro Jogo instalado", "/popup.ps3/PS3 Kit: fila terminada, 2 instalado(s)", "/beep.ps3?1"],
            _net.Web.Gets.Select(Uri.UnescapeDataString));
        Assert.DoesNotContain(_net.Web.Gets, g => g.Contains(' '));   // nothing raw in the address
    }

    [Fact]
    public async Task NoticeTurnedOff_NothingGoesToTheTv()
    {
        var queue = Make();
        queue.NotifyOnTv = false;
        queue.AddItems([Pkg("Jogo")]);

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Empty(_net.Web.Gets);
    }

    [Fact]
    public async Task Shutdown_AllConfirmed_TurnsThePs3Off_AndTheOptionGoesBackToOff()
    {
        var queue = Make();
        queue.ShutdownWhenDone = true;
        queue.AddItems([Pkg("Jogo")]);

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Equal("/shutdown.ps3", _net.Web.Gets[^1]);
        Assert.False(queue.ShutdownWhenDone);
        Assert.Equal(Strings.Queue_ShutdownDone, queue.Notice);
    }

    [Fact]
    public async Task Shutdown_SomethingFailed_Ps3StaysOn()
    {
        var queue = Make();
        queue.ShutdownWhenDone = true;
        queue.AddItems([Pkg("Bom"), Stuck("Ruim")]);

        await queue.StartCommand.ExecuteAsync(null);

        Assert.DoesNotContain("/shutdown.ps3", _net.Web.Gets);
        Assert.Equal(Strings.Queue_ShutdownNotSafe, queue.Notice);
        Assert.Contains(_net.Web.Gets, g => g.Contains("com%20problema"));
    }

    [Fact]
    public async Task Shutdown_QueueStoppedByThePerson_Ps3StaysOn()
    {
        var queue = Make();
        queue.ShutdownWhenDone = true;
        queue.AddItems([Pkg("Jogo")]);
        _net.Web.OnInstall = queue.Cancel;

        await queue.StartCommand.ExecuteAsync(null);

        Assert.DoesNotContain("/shutdown.ps3", _net.Web.Gets);
    }

    [Theory]
    [InlineData("PS3 Kit: Ação & Reação/2 instalado", "PS3 Kit: Acao Reacao 2 instalado")]
    [InlineData("a?b%c$d#e", "a b c d e")]
    public void TvText_IsPlainAndSafeForTheAddress(string text, string expected) =>
        Assert.Equal(expected, QueueViewModel.TvText(text));
}
