using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;

namespace PS3Kit.App.Tests;

public sealed class MainConsoleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-mainconsole-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class NoShell : IShellService
    {
        public void OpenFolder(string path) { }
        public void OpenPage(string url) { }
    }

    [Fact]
    public async Task ConsoleScreen_OnlyAfterConnecting_AndBackReturnsToTheQueue()
    {
        var net = new FakeNetwork();
        var dialogs = new FakeDialogs();
        var config = new AppConfig(Path.Combine(_dir, "config.json"));
        var queue = new QueueViewModel(net, new SentRegistry(Path.Combine(_dir, "enviados.json")), dialogs, new NoTaskbar(), new AwakeCounter().Start);
        var console = new ConsoleViewModel(dialogs, new NoShell(), config, () => queue.IsRunning);
        var connect = new ConnectViewModel(net, config, dialogs) { Ip = "192.168.0.50" };
        var main = new MainViewModel(connect, queue, dialogs, console);

        Assert.False(main.ShowConsoleCommand.CanExecute(null));

        await connect.ConnectCommand.ExecuteAsync(null);
        Assert.Same(queue, main.Current);
        Assert.True(main.ShowConsoleCommand.CanExecute(null));

        main.ShowConsoleCommand.Execute(null);
        Assert.Same(console, main.Current);
        Assert.Contains("192.168.0.50", console.Title);
        Assert.False(main.ShowConsoleCommand.CanExecute(null));

        console.BackCommand.Execute(null);
        Assert.Same(queue, main.Current);
    }
}
