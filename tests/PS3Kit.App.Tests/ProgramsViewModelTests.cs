using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Programs;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class ProgramsViewModelTests
{
    private sealed class Shell : IShellService
    {
        public readonly List<string> Pages = [];
        public void OpenFolder(string path) { }
        public void OpenPage(string url) => Pages.Add(url);
    }

    private sealed class Source : IProgramSource
    {
        public readonly List<string> Asked = [];
        public readonly List<string> Downloaded = [];
        public Exception? LookupFails;
        public Exception? DownloadFails;

        public Task<ProgramRelease> LatestAsync(Ps3Program program, CancellationToken ct)
        {
            Asked.Add(program.Id);
            if (LookupFails is not null) throw LookupFails;
            return Task.FromResult(new ProgramRelease(program, "v9", program.Id + ".pkg", new Uri(program.DownloadPrefix + "v9/x.pkg"), 6 << 20, new string('a', 64),
                new DateTime(2026, 10, 17, 12, 0, 0, DateTimeKind.Utc)));
        }

        public Task<string> DownloadAsync(ProgramRelease release, string folder, IProgress<double>? progress, CancellationToken ct)
        {
            if (DownloadFails is not null) throw DownloadFails;
            Downloaded.Add(release.FileName);
            return Task.FromResult(Path.Combine(folder, release.FileName));
        }
    }

    private readonly FakeDialogs _dialogs = new() { Answer = true };
    private readonly Shell _shell = new();
    private readonly Source _source = new();
    private readonly List<string> _queued = [];
    private bool _queueTakes = true;

    private ProgramsViewModel Make(bool withSource = true)
    {
        var vm = new ProgramsViewModel(_dialogs, _shell, withSource ? _source : null, @"C:\dados\programas", files => { if (_queueTakes) _queued.AddRange(files); return _queueTakes; });
        return vm;
    }

    private static ProgramRow Row(ProgramsViewModel vm, string id) => vm.Rows.Single(r => r.Program.Id == id);

    [Fact]
    public void NothingIsAskedOfTheInternet_UntilAClick()
    {
        var vm = Make();
        vm.Attach(new FakeNetwork().Session);
        Assert.Empty(_source.Asked);
        Assert.Contains("1.47", Row(vm, "webman").InstalledText);   // from the connection, not from the internet
    }

    [Fact]
    public async Task CheckVersions_ShowsWhatTheAuthorHas_OnlyForTheOnesThatDownload()
    {
        var vm = Make();
        await vm.CheckVersionsCommand.ExecuteAsync(null);

        Assert.Contains("v9", Row(vm, "ezremote").AvailableText);
        Assert.Contains("17/10/2026", Row(vm, "ezremote").AvailableText);
        Assert.Equal("", Row(vm, "irisman").AvailableText);
        Assert.DoesNotContain("irisman", _source.Asked);
        Assert.Null(vm.Status);
    }

    [Fact]
    public async Task CheckVersions_RateLimited_SaysSo_AndStopsAsking()
    {
        _source.LookupFails = new ReleaseLookupException(ReleaseProblem.RateLimited, "limite");
        var vm = Make();
        await vm.CheckVersionsCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Programs_RateLimited, vm.Status);
        Assert.Single(_source.Asked);
    }

    [Fact]
    public async Task Download_CheckedFile_GoesToTheQueue_AndTheQueueIsShown()
    {
        var vm = Make();
        var shown = 0;
        vm.QueueRequested += () => shown++;

        await Row(vm, "ezremote").DownloadCommand.ExecuteAsync(null);

        Assert.Equal([@"C:\dados\programas\ezremote.pkg"], _queued);
        Assert.Equal(1, shown);
        Assert.Contains("ezremote.pkg", Row(vm, "ezremote").Status);
        Assert.Empty(_dialogs.Questions);   // no warning for an ordinary program
    }

    [Fact]
    public async Task QueueRunning_TheScreenDoesNotSayTheFileIsInIt()
    {
        _queueTakes = false;
        var vm = Make();
        var shown = 0;
        vm.QueueRequested += () => shown++;

        await Row(vm, "ezremote").DownloadCommand.ExecuteAsync(null);
        Assert.Contains("não entrou na fila", Row(vm, "ezremote").Status);

        _dialogs.Picked = [@"C:\baixados\ps3-ezremote-client.pkg"];
        Row(vm, "ezremote").AlreadyHaveCommand.Execute(null);
        Assert.Equal(Strings.Programs_PickedNotTaken, Row(vm, "ezremote").Status);
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task Download_SumDoesNotMatch_NothingGoesToTheQueue_AndTheRowSaysWhy()
    {
        _source.DownloadFails = new DownloadMismatchException("a soma do arquivo baixado não confere com a publicada pelo autor");
        var vm = Make();

        await Row(vm, "ezremote").DownloadCommand.ExecuteAsync(null);

        Assert.Empty(_queued);
        Assert.Contains("não confere", Row(vm, "ezremote").Status);
        Assert.False(Row(vm, "ezremote").IsBusy);
    }

    [Fact]
    public async Task Download_InternetDown_SaysSo_AndAlreadyHaveStillWorks()
    {
        _source.LookupFails = new ReleaseLookupException(ReleaseProblem.Offline, "sem rede");
        var vm = Make();
        await Row(vm, "ezremote").DownloadCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Programs_Offline, Row(vm, "ezremote").Status);

        _dialogs.Picked = [@"C:\baixados\ps3-ezremote-client.pkg"];
        Row(vm, "ezremote").AlreadyHaveCommand.Execute(null);
        Assert.Equal([@"C:\baixados\ps3-ezremote-client.pkg"], _queued);
        Assert.Empty(_dialogs.Questions);   // the author's own file name: nothing to ask
    }

    [Fact]
    public void AlreadyHave_AFileWithAnotherName_AsksFirst_AndANoQueuesNothing()
    {
        var vm = Make();
        _dialogs.Picked = [@"C:\baixados\outra-coisa.pkg"];

        _dialogs.Answer = false;
        Row(vm, "ezremote").AlreadyHaveCommand.Execute(null);
        Assert.Empty(_queued);
        Assert.Contains("outra-coisa.pkg", Assert.Single(_dialogs.Questions));
        Assert.Contains("ezRemote Client", _dialogs.Questions[0]);

        _dialogs.Answer = true;
        Row(vm, "ezremote").AlreadyHaveCommand.Execute(null);
        Assert.Equal([@"C:\baixados\outra-coisa.pkg"], _queued);

        // A program with no published file name: any package passes without a question, anything else asks.
        _dialogs.Questions.Clear();
        _dialogs.Picked = [@"C:\baixados\irisman-4.90.pkg"];
        Row(vm, "irisman").AlreadyHaveCommand.Execute(null);
        Assert.Empty(_dialogs.Questions);
        _dialogs.Picked = [@"C:\baixados\leia-me.txt"];
        Row(vm, "irisman").AlreadyHaveCommand.Execute(null);
        Assert.Single(_dialogs.Questions);
    }

    [Fact]
    public async Task WebManUpdate_AsksFirst_AndANoDownloadsNothing()
    {
        _dialogs.Answer = false;
        var vm = Make();

        await Row(vm, "webman").DownloadCommand.ExecuteAsync(null);

        Assert.Contains("pendrive", Assert.Single(_dialogs.Questions));
        Assert.Empty(_source.Asked);
        Assert.Empty(_queued);
    }

    [Fact]
    public void PageOnlyPrograms_CannotDownload_ButOpenTheAuthorsPage()
    {
        var vm = Make();
        var iris = Row(vm, "irisman");

        Assert.False(iris.DownloadCommand.CanExecute(null));
        Assert.Equal(Strings.Programs_PageOnly, iris.PageOnlyNote);
        iris.OpenPageCommand.Execute(null);
        Assert.Equal(["https://github.com/aldostools/IRISMAN/releases"], _shell.Pages);
    }

    [Fact]
    public void WithoutASource_TheDemoNeverTouchesTheInternet()
    {
        var vm = Make(withSource: false);
        Assert.False(vm.CheckVersionsCommand.CanExecute(null));
    }

    [Fact]
    public async Task InstalledVersion_ComesFromTheProgramsFolderOnThePs3()
    {
        var net = new FakeNetwork();
        var there = true;
        net.Web.Page = url => there && url.Contains("IRISMAN00") ? "<table><tr><td align=top>APP_VER<td>02.40</tr><tr><td align=top>TITLE<td>Programa</tr></table>" : "";
        var vm = Make();
        vm.Attach(net.Session);

        await vm.ReadInstalledAsync();

        Assert.Equal("No PS3: versão 02.40", Row(vm, "irisman").InstalledText);
        there = false;
        await vm.ReadInstalledAsync();
        Assert.Equal(Strings.Programs_NotInstalled, Row(vm, "irisman").InstalledText);
        Assert.DoesNotContain(net.Web.Gets, g => g.Contains('?'));
    }
}
