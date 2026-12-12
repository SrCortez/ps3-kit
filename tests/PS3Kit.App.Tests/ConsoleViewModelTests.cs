using System.Net.Http;
using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class ConsoleViewModelTests : IDisposable
{
    private const string Page = "<font>&starf; Status:  Installing PKG</font><a>CPU: 54°C (MAX: 68°C)<br>RSX: 59°C</a><a href=\"/dev_hdd0\">HDD:  190.8 GB Livres</a>"
        + "<a>Velocidade do Cooler:  29% (0x4C)</a><a><label title=\"Startup\"><img></label> 05:24:51</a>";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-console-" + Guid.NewGuid().ToString("N"));
    private readonly FakeNetwork _net = new();
    private readonly FakeDialogs _dialogs = new() { Answer = true };
    private readonly FakeShell _shell = new();
    private readonly FakeReleases _releases = new();
    private bool _queueRunning;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class FakeShell : IShellService
    {
        public readonly List<string> Pages = [];
        public void OpenFolder(string path) { }
        public void OpenPage(string url) => Pages.Add(url);
    }

    private sealed class FakeReleases : IReleaseCheck
    {
        public WebManRelease? Latest;
        public int Calls;
        public Task<WebManRelease?> LatestWebManAsync(CancellationToken ct) { Calls++; return Task.FromResult(Latest); }
    }

    private AppConfig Config => new(Path.Combine(_dir, "config.json"));

    private ConsoleViewModel Make(string version = "1.47.50e")
    {
        var vm = new ConsoleViewModel(_dialogs, _shell, Config, () => _queueRunning, _releases, () => new DateTime(2026, 12, 11, 21, 40, 5));
        vm.Attach(new Ps3Session("192.168.0.50", _net.Web, new WebManInfo(version, "4.92", 200), []));
        return vm;
    }

    [Fact]
    public async Task Refresh_ShowsWhatThePageSays()
    {
        _net.Web.Page = _ => Page;
        var vm = Make();

        await vm.RefreshAsync();

        Assert.Equal("54 °C (máxima desde que ligou: 68 °C)", vm.CpuText);
        Assert.Equal("59 °C", vm.RsxText);
        Assert.Equal("29%", vm.FanText);
        Assert.Equal("190,8 GB", vm.FreeText);
        Assert.Equal("5 h 24 min", vm.UptimeText);
        Assert.Equal(Strings.Console_Installing, vm.ActivityText);
        Assert.Contains("21:40:05", vm.ReadText);
        Assert.Null(vm.LowSpaceHint);
    }

    [Fact]
    public async Task Refresh_Ps3Silent_KeepsTheLastNumbersAndSaysSo()
    {
        _net.Web.Page = _ => Page;
        var vm = Make();
        await vm.RefreshAsync();
        _net.Web.Silent = true;

        await vm.RefreshAsync();

        Assert.Equal("59 °C", vm.RsxText);
        Assert.Equal(Strings.Console_NoAnswer, vm.ReadText);
    }

    [Fact]
    public async Task Refresh_LittleSpace_ShowsTheHint()
    {
        _net.Web.Page = _ => "<a href=\"/dev_hdd0\">HDD:  4.2 GB Livres</a>";
        var vm = Make();

        await vm.RefreshAsync();

        Assert.Equal(Strings.Console_LowSpaceHint, vm.LowSpaceHint);
        Assert.Equal(Strings.Connect_Unknown, vm.CpuText);   // a field the page did not bring is "?" and nothing breaks
    }

    [Theory]
    [InlineData("Restart", "/restart.ps3")]
    [InlineData("Shutdown", "/shutdown.ps3")]
    [InlineData("ReloadXmb", "/reloadxmb.ps3")]
    public async Task Button_AsksFirst_ThenSendsItsCommand(string button, string command)
    {
        var vm = Make();

        await Command(vm, button).ExecuteAsync(null);

        Assert.Single(_dialogs.Questions);
        Assert.Equal([command], _net.Web.Gets);
        Assert.NotNull(vm.Notice);
    }

    [Fact]
    public async Task RefreshList_UsesTheSameCallAsTheQueue()
    {
        var vm = Make();
        await vm.RefreshListCommand.ExecuteAsync(null);
        Assert.Equal(1, _net.Web.Refreshes);
    }

    [Theory]
    [InlineData("Restart")]
    [InlineData("Shutdown")]
    [InlineData("ReloadXmb")]
    [InlineData("RefreshList")]
    public async Task Button_AnswerNo_SendsNothing(string button)
    {
        _dialogs.Answer = false;
        var vm = Make();

        await Command(vm, button).ExecuteAsync(null);

        Assert.Empty(_net.Web.Gets);
        Assert.Equal(0, _net.Web.Refreshes);
    }

    [Theory]
    [InlineData("Restart")]
    [InlineData("Shutdown")]
    [InlineData("ReloadXmb")]
    [InlineData("RefreshList")]
    public async Task Button_QueueRunning_IsRefused_WithTheReason_AndNoQuestion(string button)
    {
        var vm = Make();
        _queueRunning = true;
        vm.QueueStateChanged();

        Assert.False(Command(vm, button).CanExecute(null));
        Assert.Equal(Strings.Console_QueueRunning, vm.ActionDisabledReason);
        await Command(vm, button).ExecuteAsync(null);   // even if something calls it anyway

        Assert.Empty(_dialogs.Questions);
        Assert.Empty(_net.Web.Gets);
        Assert.Equal(0, _net.Web.Refreshes);
    }

    [Fact]
    public async Task Button_Ps3Silent_SaysSo()
    {
        var vm = Make();
        _net.Web.Silent = true;
        await vm.ReloadXmbCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Console_ActionFailed, vm.Notice);
    }

    [Fact]
    public async Task NewerWebMan_IsAnnounced_AndTheLinkOpensTheAuthorsPage()
    {
        _releases.Latest = new WebManRelease(WebManVersion.Find("1.47.50g")!, GitHubReleaseCheck.ReleasesPage + "/tag/1.47.50");
        var vm = Make();

        await vm.CheckVersionAsync();

        Assert.Contains("1.47.50g", vm.NewVersionText);
        Assert.Contains("1.47.50e", vm.NewVersionText);
        vm.OpenReleasePageCommand.Execute(null);
        Assert.Equal([GitHubReleaseCheck.ReleasesPage + "/tag/1.47.50"], _shell.Pages);
    }

    [Fact]
    public async Task SameOrOlderWebMan_OrNoInternet_SaysNothing()
    {
        var vm = Make("1.47.50g");
        _releases.Latest = new WebManRelease(WebManVersion.Find("1.47.50g")!, GitHubReleaseCheck.ReleasesPage);
        await vm.CheckVersionAsync();
        Assert.Null(vm.NewVersionText);

        _releases.Latest = null;
        await vm.CheckVersionAsync();
        Assert.Null(vm.NewVersionText);
        Assert.False(vm.OpenReleasePageCommand.CanExecute(null));
    }

    [Fact]
    public async Task CheckTurnedOff_NeverAsksTheInternet_AndTheChoiceIsKept()
    {
        var vm = Make();
        vm.CheckWebManVersion = false;

        await vm.CheckVersionAsync();

        Assert.Equal(0, _releases.Calls);
        Assert.False(Config.CheckWebManVersion);
        Assert.False(Make().CheckWebManVersion);
    }

    [Theory]
    [InlineData("{\"tag_name\":\"1.47.50\",\"name\":\"webMAN MOD 1.47.50g\",\"html_url\":\"https://github.com/aldostools/webMAN-MOD/releases/tag/1.47.50\",\"prerelease\":false}", "1.47.50g", "https://github.com/aldostools/webMAN-MOD/releases/tag/1.47.50")]
    [InlineData("{\"tag_name\":\"1.48.01\",\"name\":\"nova\",\"html_url\":\"https://outro.example/x\"}", "1.48.1", "https://github.com/aldostools/webMAN-MOD/releases")]
    public void ReleaseAnswer_IsRead_AndOnlyTheAuthorsPageIsEverOpened(string json, string version, string page)
    {
        var release = GitHubReleaseCheck.Parse(json)!;
        Assert.Equal(version, release.Version.ToString());
        Assert.Equal(page, release.PageUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"message\":\"rate limit\"}")]
    [InlineData("{\"name\":\"webMAN MOD 1.49\",\"prerelease\":true}")]
    [InlineData("<html>")]
    public void ReleaseAnswer_NotUnderstood_IsNothing(string json) => Assert.Null(GitHubReleaseCheck.Parse(json));

    [Fact]
    public async Task NoInternet_TheCheckReturnsNothing_AndDoesNotThrow()
    {
        using var http = new HttpClient(new Offline());
        Assert.Null(await new GitHubReleaseCheck(http).LatestWebManAsync(CancellationToken.None));
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("sem rede");
    }

    private static CommunityToolkit.Mvvm.Input.IAsyncRelayCommand Command(ConsoleViewModel vm, string name) => name switch
    {
        "Restart" => vm.RestartCommand,
        "Shutdown" => vm.ShutdownCommand,
        "ReloadXmb" => vm.ReloadXmbCommand,
        _ => vm.RefreshListCommand,
    };
}
