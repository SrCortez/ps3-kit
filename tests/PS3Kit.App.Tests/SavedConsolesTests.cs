using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class SavedConsolesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-consoles-" + Guid.NewGuid().ToString("N"));
    private AppConfig Config() => new(Path.Combine(_dir, "config.json"), b => b, b => b);

    public SavedConsolesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    /// <summary>A network where the console that answers has an identity.</summary>
    private sealed class Net(string consoleId) : IPs3Network
    {
        private readonly FakeNetwork _inner = new();
        public string? LastIp;
        public PS3Kit.Core.Queue.IClock Clock => _inner.Clock;
        public Task<IReadOnlyList<FoundPs3>> ScanAsync(CancellationToken ct) => _inner.ScanAsync(ct);
        public Task<ConnectResult> ConnectAsync(string ip, CancellationToken ct)
        {
            LastIp = ip;
            return Task.FromResult(new ConnectResult(_inner.Web, new WebManInfo("1.47", "4.92", 200, ConsoleId: consoleId), []));
        }
        public SenderLease CreateSender(Ps3Session session, bool ps3Pulls, PS3Kit.Core.Items.SentRegistry registry) => _inner.CreateSender(session, ps3Pulls, registry);
    }

    [Fact]
    public void Config_RemembersEachConsoleOnce_KeepsTheNickname_AndUpdatesTheAddress()
    {
        var config = Config();
        config.RememberConsole("aaaaaaaaaaaa", "192.168.0.50");
        config.RememberConsole("bbbbbbbbbbbb", "192.168.0.51");
        config.RenameConsole("aaaaaaaaaaaa", "  PS3 da sala  ");
        config.RememberConsole("aaaaaaaaaaaa", "192.168.0.77");   // the router gave it another address

        Assert.Equal([("aaaaaaaaaaaa", "PS3 da sala", "192.168.0.77"), ("bbbbbbbbbbbb", "PS3 2", "192.168.0.51")],
            Config().LoadConsoles().Select(c => (c.Id, c.Name, c.Ip)));

        config.RenameConsole("aaaaaaaaaaaa", "   ");   // an empty nickname is not a nickname
        config.ForgetConsole("bbbbbbbbbbbb");
        Assert.Equal(["PS3 da sala"], Config().LoadConsoles().Select(c => c.Name));
    }

    [Fact]
    public async Task Connecting_SavesTheConsole_AndTheSavedRowConnectsWithItsAddress()
    {
        var config = Config();
        var net = new Net("aaaaaaaaaaaa");
        var vm = new ConnectViewModel(net, config, new FakeDialogs());
        Assert.False(vm.HasSaved);

        vm.Ip = "192.168.0.50";
        await vm.ConnectCommand.ExecuteAsync(null);

        var row = Assert.Single(vm.Saved);
        Assert.Equal(("PS3 1", "192.168.0.50"), (row.Name, row.Ip));

        row.Name = "PS3 do quarto";
        Assert.Equal("PS3 do quarto", Config().LoadConsoles()[0].Name);

        vm.Ip = "";
        net.LastIp = null;
        Assert.Single(vm.Saved).ConnectCommand.Execute(null);
        Assert.Equal("192.168.0.50", net.LastIp);

        Assert.Single(vm.Saved).ForgetCommand.Execute(null);
        Assert.False(vm.HasSaved);
    }

    [Fact]
    public void ConfigThatCannotBeReadRightNow_IsNotReplacedByAnEmptyOne()
    {
        var dir = Directory.CreateTempSubdirectory("ps3kit-cfg").FullName;
        try
        {
            var file = Path.Combine(dir, "config.json");
            var config = new AppConfig(file, b => b, b => b);
            config.SaveLanguage("en");
            config.SaveLastIp("192.168.0.50");
            var before = File.ReadAllText(file);

            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))   // another program holds it
                config.SaveLastIp("192.168.0.99");

            Assert.Equal(before, File.ReadAllText(file));
            Assert.Equal("en", config.LoadLanguage());
            Assert.Equal([file], Directory.GetFiles(dir));   // no temporary file left behind
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
