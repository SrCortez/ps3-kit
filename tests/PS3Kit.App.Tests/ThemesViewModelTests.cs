using System.Net.Http;
using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Programs;
using PS3Kit.Core.Themes;

namespace PS3Kit.App.Tests;

public sealed class ThemesViewModelTests
{
    private sealed class Shell : IShellService
    {
        public readonly List<string> Pages = [];
        public void OpenFolder(string path) { }
        public void OpenPage(string url) => Pages.Add(url);
    }

    private sealed class Source : IThemeSource
    {
        public List<ThemeEntry> Themes = [Entry("um", "Tema Um"), Entry("dois", "Tema Dois", page: false)];
        public readonly List<string> Languages = [];
        public readonly List<string> Previewed = [];
        public readonly List<string> Downloaded = [];
        public Exception? ListFails;
        public Exception? DownloadFails;
        public TaskCompletionSource<string>? DownloadGate;

        public Task<IReadOnlyList<ThemeEntry>> ListAsync(string language, CancellationToken ct)
        {
            Languages.Add(language);
            if (ListFails is not null) throw ListFails;
            return Task.FromResult<IReadOnlyList<ThemeEntry>>([.. Themes]);
        }

        public Task<byte[]?> PreviewAsync(ThemeEntry theme, CancellationToken ct)
        {
            Previewed.Add(theme.Slug);
            return Task.FromResult<byte[]?>(theme.Preview is null ? null : [1, 2, 3]);
        }

        public Task<string> DownloadAsync(ThemeEntry theme, string folder, IProgress<double>? progress, CancellationToken ct)
        {
            if (DownloadFails is not null) throw DownloadFails;
            Downloaded.Add(theme.FileName);
            return DownloadGate?.Task ?? Task.FromResult(Path.Combine(folder, theme.FileName));
        }
    }

    private static ThemeEntry Entry(string slug, string name, bool page = true, string version = "1.0") => new(slug, name, "Fulano", "CC BY 4.0", version, "Cidade", "Um comentário.",
        true, false, slug + ".p3t", 800_000, new string('a', 64), new Uri($"https://temas.example/arquivos/{slug}.p3t"),
        page ? new Uri($"https://temas.example/amostras/{slug}/ps3.jpg") : null, page ? new Uri($"https://temas.example/tema/{slug}/") : null);

    private readonly Shell _shell = new();
    private readonly Source _source = new();
    private readonly List<string> _queued = [];
    private readonly List<string> _names = [];
    private bool _queueTakes = true;

    private ThemesViewModel Make(bool withSource = true) =>
        new(_shell, withSource ? _source : null, @"C:\dados\temas", (file, name) => { if (_queueTakes) { _queued.Add(file); _names.Add(name); } return _queueTakes; });

    [Fact]
    public async Task QueueRunning_TheScreenDoesNotSayTheThemeIsInIt()
    {
        _queueTakes = false;
        var vm = Make();
        await vm.OpenedAsync();
        var shown = 0;
        vm.QueueRequested += () => shown++;
        await vm.SendAsync(vm.Rows[0]);
        Assert.Contains("não entrou na fila", vm.Rows[0].Status);
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task Opening_ReadsTheCatalogueOnce_AndShowsEachThemeWithCreditAndPreview()
    {
        var vm = Make();
        Assert.Empty(_source.Languages);   // nothing is asked before the screen opens

        await vm.OpenedAsync();
        await vm.Previews;
        await vm.OpenedAsync();            // coming back to the screen does not ask again

        Assert.Equal(["pt"], _source.Languages);
        Assert.Equal(["Tema Um", "Tema Dois"], vm.Rows.Select(r => r.Name));
        Assert.Null(vm.Status);
        var row = vm.Rows[0];
        Assert.Contains("Fulano", row.Credit);
        Assert.Contains("CC BY 4.0", row.Credit);
        Assert.Contains("1.0", row.Credit);
        Assert.Contains("Cidade", row.Details);
        Assert.Equal(new byte[] { 1, 2, 3 }, row.Preview);
        Assert.Null(vm.Rows[1].Preview);
    }

    [Fact]
    public async Task Refresh_BringsANewThemeOfTheCatalogue()
    {
        var vm = Make();
        await vm.OpenedAsync();
        _source.Themes.Add(Entry("tres", "Tema Três"));

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(["Tema Um", "Tema Dois", "Tema Três"], vm.Rows.Select(r => r.Name));
    }

    [Theory]
    [InlineData(CatalogProblem.Offline)]
    [InlineData(CatalogProblem.NotFound)]
    [InlineData(CatalogProblem.Unreadable)]
    [InlineData(CatalogProblem.NewerFormat)]
    public async Task CatalogueDown_SaysWhy_KeepsWhatWasOnScreen_AndTriesAgainNextTime(CatalogProblem problem)
    {
        var vm = Make();
        await vm.OpenedAsync();
        _source.ListFails = new CatalogException(problem, "x");

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.False(string.IsNullOrWhiteSpace(vm.Status));
        Assert.Equal(2, vm.Rows.Count);
        Assert.True(vm.RefreshCommand.CanExecute(null));

        var fresh = Make();
        await fresh.OpenedAsync();
        Assert.Empty(fresh.Rows);
        _source.ListFails = null;
        await fresh.OpenedAsync();   // the first reading failed: opening the screen again asks again
        Assert.Equal(2, fresh.Rows.Count);
    }

    [Fact]
    public async Task EmptyCatalogue_SaysSo()
    {
        _source.Themes.Clear();
        var vm = Make();
        await vm.OpenedAsync();
        Assert.Equal(Strings.Themes_Empty, vm.Status);
    }

    [Fact]
    public async Task Demo_NeverAsksTheInternet_AndSaysWhyTheListIsEmpty()
    {
        var vm = Make(withSource: false);
        await vm.OpenedAsync();
        Assert.Equal(Strings.Themes_NoSource, vm.Status);
        Assert.False(vm.RefreshCommand.CanExecute(null));
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public async Task Send_DownloadsChecksAndQueues_ThenShowsTheQueue()
    {
        var vm = Make();
        await vm.OpenedAsync();
        var shown = 0;
        vm.QueueRequested += () => shown++;

        await vm.Rows[0].SendCommand.ExecuteAsync(null);

        Assert.Equal(["um.p3t"], _source.Downloaded);
        Assert.Equal([@"C:\dados\temas\um.p3t"], _queued);
        Assert.Equal(["Tema Um"], _names);
        Assert.Equal(1, shown);
        Assert.Contains("Tema Um", vm.Rows[0].Status);
        Assert.False(vm.Rows[0].IsBusy);
    }

    [Fact]
    public async Task Send_WhileDownloading_TheButtonIsOff_AndARefreshKeepsTheRow()
    {
        var vm = Make();
        await vm.OpenedAsync();
        _source.DownloadGate = new TaskCompletionSource<string>();
        var row = vm.Rows[0];

        var sending = row.SendCommand.ExecuteAsync(null);
        Assert.True(row.IsBusy);
        Assert.False(row.SendCommand.CanExecute(null));
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Same(row, vm.Rows[0]);

        _source.DownloadGate.SetResult(@"C:\dados\temas\um.p3t");
        await sending;
        Assert.Single(_queued);
    }

    [Fact]
    public async Task Send_WrongSum_IsRefused_AndNothingGoesToTheQueue()
    {
        var vm = Make();
        await vm.OpenedAsync();
        _source.DownloadFails = new DownloadMismatchException("a soma do arquivo baixado não confere com a publicada");

        await vm.Rows[0].SendCommand.ExecuteAsync(null);

        Assert.Empty(_queued);
        Assert.Contains("soma", vm.Rows[0].Status);
        Assert.True(vm.Rows[0].SendCommand.CanExecute(null));
    }

    [Fact]
    public async Task Send_InternetDrops_SaysSo_AndNothingGoesToTheQueue()
    {
        var vm = Make();
        await vm.OpenedAsync();
        _source.DownloadFails = new HttpRequestException("sem rede");

        await vm.Rows[1].SendCommand.ExecuteAsync(null);

        Assert.Empty(_queued);
        Assert.Equal(Strings.Themes_DownloadFailed, vm.Rows[1].Status);
    }

    [Fact]
    public async Task OpenPage_OpensTheThemesPageOnTheSite_OnlyWhenTheCatalogueGivesOne()
    {
        var vm = Make();
        await vm.OpenedAsync();

        vm.Rows[0].OpenPageCommand.Execute(null);
        vm.Rows[1].OpenPageCommand.Execute(null);

        Assert.Equal(["https://temas.example/tema/um/"], _shell.Pages);
        Assert.True(vm.Rows[0].HasPage);
        Assert.False(vm.Rows[1].HasPage);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData("http://temas.example/catalogo.json", null)]              // not https
    [InlineData("isto não é endereço", null)]
    [InlineData("https://temas.example/catalogo.json", "https://temas.example/catalogo.json")]
    [InlineData("http://localhost:4321/catalogo.json", "http://localhost:4321/catalogo.json")]
    public void CatalogueOverride_OnlyHttps_OrThisComputer(string? value, string? expected) =>
        Assert.Equal(expected, App.ThemeCatalogOverride(value)?.AbsoluteUri);
}
