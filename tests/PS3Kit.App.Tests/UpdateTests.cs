using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class Releases(OwnRelease? latest) : IOwnReleaseCheck
    {
        public int Calls;
        public Task<OwnRelease?> LatestAsync(CancellationToken ct) { Calls++; return Task.FromResult(latest); }
    }

    private sealed class Shell : IShellService
    {
        public string? Page;
        public void OpenFolder(string path) { }
        public void OpenPage(string url) => Page = url;
    }

    private AppConfig Config() => new(Path.Combine(_dir, "config.json"));
    private static OwnRelease Release(string v) => new(WebManVersion.Find(v)!, GitHubOwnReleaseCheck.UpdatePage);

    [Fact]
    public async Task Newer_ShowsTheStrip_OpensThePage_AndLaterHidesIt()
    {
        var shell = new Shell();
        var vm = new UpdateViewModel(new Releases(Release("0.10.0")), shell, Config(), "0.9.1");
        await vm.CheckAsync();
        Assert.Contains("0.10.0", vm.Text);
        Assert.Contains("0.9.1", vm.Text);
        vm.OpenCommand.Execute(null);
        Assert.Equal("https://ps3kit.pages.dev/atualizar/", shell.Page);
        vm.LaterCommand.Execute(null);
        Assert.Null(vm.Text);
    }

    [Theory]
    [InlineData("0.3.0")]
    [InlineData("0.2.0")]
    [InlineData(null)]
    public async Task SameOlderOrNoAnswer_ShowsNothing(string? latest)
    {
        var vm = new UpdateViewModel(new Releases(latest is null ? null : Release(latest)), new Shell(), Config(), "0.3.0");
        await vm.CheckAsync();
        Assert.Null(vm.Text);
    }

    [Fact]
    public async Task TurnedOff_IsRemembered_AndNothingIsAsked()
    {
        var releases = new Releases(Release("9.0.0"));
        Assert.True(Config().CheckOwnVersion);
        new UpdateViewModel(releases, new Shell(), Config(), "0.3.0").Enabled = false;
        var vm = new UpdateViewModel(releases, new Shell(), Config(), "0.3.0");
        await vm.CheckAsync();
        Assert.False(vm.Enabled);
        Assert.Null(vm.Text);
        Assert.Equal(0, releases.Calls);
    }

    [Fact]
    public void List_TakesTheHighest_CountsPreReleases_SkipsDrafts_AndAlwaysOpensTheSiteUpdatePage()
    {
        const string json = """
            [{"tag_name":"v0.2.0","prerelease":true,"html_url":"https://github.com/SrCortez/ps3-kit/releases/tag/v0.2.0"},
             {"tag_name":"v0.10.0","prerelease":true,"html_url":"https://example.com/x"},
             {"tag_name":"v0.9.0","html_url":"https://github.com/SrCortez/ps3-kit/releases/tag/v0.9.0"},
             {"tag_name":"v2.0.0","draft":true},{"tag_name":"nada"},7]
            """;
        var r = GitHubOwnReleaseCheck.Parse(json)!;
        Assert.Equal("0.10.0", r.Version.ToString());
        Assert.Equal("https://ps3kit.pages.dev/atualizar/", r.PageUrl);
        Assert.Equal(r.PageUrl, GitHubOwnReleaseCheck.Parse("""[{"tag_name":"v0.9.0","html_url":"https://github.com/SrCortez/ps3-kit/releases/tag/v0.9.0"}]""")!.PageUrl);
        Assert.Null(GitHubOwnReleaseCheck.Parse("{}"));
        Assert.Null(GitHubOwnReleaseCheck.Parse("[]"));
        Assert.Null(GitHubOwnReleaseCheck.Parse("<html>"));
    }

    [Fact]
    public void UpdatePage_FollowsTheLanguageOfTheInterface()
    {
        Assert.Equal("https://ps3kit.pages.dev/atualizar/", GitHubOwnReleaseCheck.UpdatePageFor(PS3Kit.App.Language.Portuguese));
        Assert.Equal("https://ps3kit.pages.dev/en/update/", GitHubOwnReleaseCheck.UpdatePageFor(PS3Kit.App.Language.English));
        Assert.Equal("https://ps3kit.pages.dev/es/actualizar/", GitHubOwnReleaseCheck.UpdatePageFor(PS3Kit.App.Language.Spanish));
    }
}
