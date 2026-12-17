using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;

namespace PS3Kit.App.Tests;

/// <summary>Test classes that point the shared records (errors, sends) at their own folder must not run side by side.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SharedRecords
{
    public const string Name = "shared records";
}

[Collection(SharedRecords.Name)]
public sealed class QueueViewModelTests : IDisposable
{
    private const long Gb = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-app-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SynchronizationContext? _saved = SynchronizationContext.Current;

    public QueueViewModelTests()
    {
        // The view model posts screen updates to the context it starts on; the tests run them inline.
        SynchronizationContext.SetSynchronizationContext(null);
        // The records go to the test folder, never to the real ones of whoever runs the tests.
        PS3Kit.App.Errors.SendLog.UseFolderForTests(_dir);
        PS3Kit.App.Errors.ErrorLog.UseFolderForTests(_dir);
    }

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(_saved);
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private (QueueViewModel Queue, FakeNetwork Net, FakeDialogs Dialogs, AwakeCounter Awake) Make()
    {
        var net = new FakeNetwork();
        var dialogs = new FakeDialogs();
        var awake = new AwakeCounter();
        var queue = new QueueViewModel(net, new SentRegistry(Path.Combine(_dir, "enviados.json")), dialogs, new NoTaskbar(), awake.Start);
        queue.Attach(net.Session);
        return (queue, net, dialogs, awake);
    }

    private static QueueItem Pkg(string title, int part) =>
        new($@"C:\nao-existe\{part} - {title}.pkg", ItemKind.Package, "KEY-" + title, title, part, 2 * Gb, ItemClassifier.PackageDir);

    [Fact]
    public void AddFiles_WithANameFromTheCaller_ShowsThatName_AndOtherFilesKeepTheirOwn()
    {
        var (queue, _, _, _) = Make();
        Directory.CreateDirectory(_dir);
        var theme = Path.Combine(_dir, "ThemeLab-Exemplo.p3t");
        var other = Path.Combine(_dir, "Outro Tema.p3t");
        File.WriteAllBytes(theme, new byte[64]);
        File.WriteAllBytes(other, new byte[64]);

        queue.AddFiles([theme, other], new Dictionary<string, string> { [theme] = "Tema de Exemplo" });

        Assert.Equal(["Outro Tema", "Tema de Exemplo"], queue.Games.Select(g => g.ToString()).Order());
    }

    [Fact]
    public void QueueViewModel_SkippedGame_PromptText()
    {
        var text = QueueViewModel.SkippedPrompt(new SkippedGame("K", "Jogo Exemplo", TimeSpan.FromMinutes(17.9)));
        Assert.Equal("Jogo Exemplo parou por 17 minutos sem progresso e foi pulado. Tentar de novo?", text);
    }

    [Fact]
    public async Task QueueViewModel_SkippedGame_SummaryAsksAndYesRequeues()
    {
        var (queue, _, _, awake) = Make();
        queue.AddItems([Pkg("Jogo Travado", 1), Pkg("Jogo Travado", 2)]);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;

        await queue.StartCommand.ExecuteAsync(null);

        Assert.NotNull(summary);
        var row = Assert.Single(summary!.Skipped);
        Assert.Equal("Jogo Travado parou por 15 minutos sem progresso e foi pulado. Tentar de novo?", row.Question);
        Assert.Empty(summary.Done);
        Assert.True(queue.IsEmpty);
        Assert.Equal(0, awake.Active);
        Assert.False(queue.IsRunning);

        var lines = File.ReadAllLines(Path.Combine(_dir, "envios.log"));
        Assert.Equal(2, lines.Length);
        Assert.Contains("1 - Jogo Travado.pkg", lines[0]);
        Assert.EndsWith("| Skipped", lines[0]);
        Assert.Contains("envio -", lines[1]);   // the second part never started

        row.YesCommand.Execute(null);

        var game = Assert.Single(queue.Games);
        Assert.Equal(2, game.Parts.Count);
        Assert.All(game.Parts, p => Assert.Equal(PartState.Waiting, p.State));
        Assert.False(row.IsOpen);
    }

    [Fact]
    public async Task QueueViewModel_KeepsPcAwakeWhileRunning_AndUsesChosenMode()
    {
        var (queue, net, _, awake) = Make();
        net.Sender.Block = true;
        net.Sender.Started = new TaskCompletionSource();
        queue.PullMode = true;
        queue.AddItems([Pkg("Jogo", 1)]);

        var run = queue.StartCommand.ExecuteAsync(null);
        await net.Sender.Started.Task;
        Assert.True(queue.IsRunning);
        Assert.Equal(1, awake.Active);
        Assert.True(net.LastPullMode);

        queue.Cancel();
        await run;
        Assert.False(queue.IsRunning);
        Assert.Equal(0, awake.Active);
        Assert.Single(queue.Games);   // the part that never ended stays for the next run
    }

    [Fact]
    public async Task SendWaitingForThePs3_SaysSoInsteadOfShowingASpeed()
    {
        var (queue, net, _, _) = Make();
        net.Sender.Block = true;
        net.Sender.Started = new TaskCompletionSource();
        net.Sender.Report = new PS3Kit.Core.Transfer.SendProgress(Gb, 2 * Gb, 0, Waiting: true);
        queue.AddItems([Pkg("Jogo", 1)]);
        var run = queue.StartCommand.ExecuteAsync(null);
        await net.Sender.Started.Task;
        for (var i = 0; i < 200 && queue.ProgressDetail is null; i++) await Task.Delay(10);   // the screen follows on its own thread

        Assert.Equal(Strings.Queue_SendWaiting, queue.ProgressDetail);
        Assert.Null(queue.SpeedText);
        Assert.Equal(50, queue.ProgressValue, 1);   // the bar keeps what had already gone

        queue.CancelCommand.Execute(null);
        await run;
    }

    [Fact]
    public async Task ClosingWithActiveQueue_AsksConfirmation()
    {
        var (queue, net, dialogs, _) = Make();
        var main = new MainViewModel(new ConnectViewModel(net, new AppConfig(Path.Combine(_dir, "config.json")), dialogs), queue, dialogs);
        Assert.True(main.ConfirmClose());   // nothing running: closes without asking
        Assert.Empty(dialogs.Questions);

        net.Sender.Block = true;
        net.Sender.Started = new TaskCompletionSource();
        queue.AddItems([Pkg("Jogo", 1)]);
        var run = queue.StartCommand.ExecuteAsync(null);
        await net.Sender.Started.Task;

        dialogs.Answer = false;
        Assert.False(main.ConfirmClose());
        Assert.Equal(Strings.Close_QueueActive, Assert.Single(dialogs.Questions));
        Assert.True(queue.IsRunning);

        dialogs.Answer = true;
        Assert.True(main.ConfirmClose());
        await run;
        Assert.False(queue.IsRunning);
    }
}
