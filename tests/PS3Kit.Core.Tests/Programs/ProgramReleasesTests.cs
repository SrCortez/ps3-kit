using System.Net;
using System.Security.Cryptography;
using PS3Kit.Core.Programs;

namespace PS3Kit.Core.Tests.Programs;

public sealed class ProgramReleasesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-prog-" + Guid.NewGuid().ToString("N"));
    // A made-up program: the rules under test are the same for every entry of the catalogue.
    private static readonly Ps3Program Example = new("exemplo", "Programa de Exemplo", "Para os testes.", "autor", "GPL-3.0", "autor/programa-ps3", @"programa-ps3\.pkg");
    private static readonly byte[] Body = Enumerable.Range(0, 5000).Select(i => (byte)i).ToArray();
    private static readonly string Sum = Convert.ToHexStringLower(SHA256.HashData(Body));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request));
        }
    }

    private static string Json(string name = "programa-ps3.pkg", string? url = null, string? digest = null, long size = 5000, bool pre = false) => $$"""
        {"tag_name":"v2.4.0","name":"Programa de Exemplo v2.4.0","prerelease":{{(pre ? "true" : "false")}},"published_at":"2026-10-17T10:00:00Z",
         "assets":[{"name":"leia-me.txt","size":10,"digest":"sha256:{{Sum}}","browser_download_url":"https://github.com/autor/programa-ps3/releases/download/v2.4.0/leia-me.txt"},
                   {"name":"{{name}}","size":{{size}},{{(digest == "" ? "" : $"\"digest\":\"{digest ?? "sha256:" + Sum}\",")}}
                    "browser_download_url":"{{url ?? "https://github.com/autor/programa-ps3/releases/download/v2.4.0/programa-ps3.pkg"}}"}]}
        """;

    [Fact]
    public void Catalog_EveryDownloadableHasAFreeLicence_AndNothingForbiddenIsListed()
    {
        Assert.All(ProgramCatalog.All.Where(p => p.CanDownload), p => Assert.Contains(p.License, new[] { "GPL-3.0", "GPL-2.0", "MIT" }));
        Assert.All(ProgramCatalog.All, p => Assert.Matches("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", p.Repo));
        Assert.Equal(ProgramCatalog.All.Count, ProgramCatalog.All.Select(p => p.Id).Distinct().Count());
        string[] never = ["pkgi", "hen", "firmware", "ofw", "cfw", "rap", "licen", "bios", "store", "loja", "nopaystation", "artemis", "cheat"];
        Assert.All(ProgramCatalog.All, p => Assert.DoesNotContain(never, w =>
            (p.Id + " " + p.Name + " " + p.Repo + " " + p.AssetPattern).Contains(w, StringComparison.OrdinalIgnoreCase) && !p.License.Contains(w)));
    }

    [Fact]
    public void Parse_PicksTheProgramsFile_WithVersionSizeAndSum()
    {
        var r = GitHubProgramSource.Parse(Example, Json())!;
        Assert.Equal(("Programa de Exemplo v2.4.0", "programa-ps3.pkg", 5000L, Sum), (r.Version, r.FileName, r.Size, r.Sha256));
        Assert.Equal(new DateTime(2026, 10, 17, 10, 0, 0, DateTimeKind.Utc), r.Published);
    }

    [Theory]
    [InlineData("https://example.com/programa-ps3.pkg")]                                                   // not the author's page
    [InlineData("https://github.com/outro/programa-ps3/releases/download/v1/programa-ps3.pkg")]              // another account
    [InlineData("https://github.com.example.com/autor/programa-ps3/releases/download/v1/programa-ps3.pkg")]
    [InlineData("http://github.com/autor/programa-ps3/releases/download/v1/programa-ps3.pkg")]            // not https
    public void Parse_AddressOutsideTheAuthorsReleases_IsRefused(string url) =>
        Assert.Null(GitHubProgramSource.Parse(Example, Json(url: url)));

    [Fact]
    public void Parse_RefusesWhatItCannotCheck()
    {
        Assert.Null(GitHubProgramSource.Parse(Example, Json(digest: "")));                 // no sum published
        Assert.Null(GitHubProgramSource.Parse(Example, Json(digest: "md5:abc")));
        Assert.Null(GitHubProgramSource.Parse(Example, Json(digest: "sha256:zz")));
        Assert.Null(GitHubProgramSource.Parse(Example, Json(name: "programa-ps3.pkg.exe")));
        Assert.Null(GitHubProgramSource.Parse(Example, Json(size: 0)));
        Assert.Null(GitHubProgramSource.Parse(Example, Json(size: GitHubProgramSource.MaxBytes + 1)));
        Assert.Null(GitHubProgramSource.Parse(Example, Json(pre: true)));
        Assert.Null(GitHubProgramSource.Parse(Example, "isto não é json"));
        Assert.Null(GitHubProgramSource.Parse(Example, "[]"));
    }

    [Fact]
    public void WebManPattern_TakesTheInstaller_NotTheOtherFilesOfThePublication()
    {
        var webman = ProgramCatalog.All.Single(p => p.IsWebMan);
        Assert.True(webman.Matches("webMAN_MOD_1.47.50_Installer.pkg"));
        Assert.False(webman.Matches("ps3netsrv_20261110_windows.zip"));
        Assert.False(webman.Matches("PS2CONFIG.pkg"));
        Assert.False(webman.Matches("x_webMAN_MOD_1.47.50_Installer.pkg.exe"));
    }

    [Fact]
    public async Task Latest_AsksOnlyTheAuthorsRepository_AndSaysWhyWhenItCannot()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json()) });
        var r = await new GitHubProgramSource(new HttpClient(server)).LatestAsync(Example, default);
        Assert.Equal("programa-ps3.pkg", r.FileName);
        Assert.Equal(["https://api.github.com/repos/autor/programa-ps3/releases/latest"], server.Asked);

        async Task<ReleaseProblem> Problem(Func<HttpRequestMessage, HttpResponseMessage> answer) =>
            (await Assert.ThrowsAsync<ReleaseLookupException>(() => new GitHubProgramSource(new HttpClient(new Server(answer))).LatestAsync(Example, default))).Problem;

        Assert.Equal(ReleaseProblem.RateLimited, await Problem(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        Assert.Equal(ReleaseProblem.NotFound, await Problem(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Equal(ReleaseProblem.Offline, await Problem(_ => throw new HttpRequestException("sem rede")));
        Assert.Equal(ReleaseProblem.NoSuitableFile, await Problem(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json(digest: "")) }));
    }

    [Fact]
    public async Task Latest_TwoProgramsOfTheSamePage_AskGitHubOnce_AndAgainOnlyAfterAWhile()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json()) });
        var now = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        var source = new GitHubProgramSource(new HttpClient(server)) { Clock = () => now };

        await source.LatestAsync(Example, default);
        await source.LatestAsync(Example with { Id = "outro" }, default);
        Assert.Single(server.Asked);

        now += GitHubProgramSource.PageLife + TimeSpan.FromSeconds(1);
        await source.LatestAsync(Example, default);
        Assert.Equal(2, server.Asked.Count);
    }

    private ProgramRelease Release(long size = 5000, string? sum = null, string? url = null) =>
        new(Example, "v1", "programa-ps3.pkg", new Uri(url ?? "https://github.com/autor/programa-ps3/releases/download/v1/programa-ps3.pkg"), size, sum ?? Sum, null);

    private static GitHubProgramSource Serving(byte[] body) =>
        new(new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) })));

    [Fact]
    public async Task Download_RightSizeAndSum_LeavesTheFile_AndNoPartFile()
    {
        var seen = new List<double>();
        var path = await Serving(Body).DownloadAsync(Release(), _dir, new Collect(seen), default);

        Assert.Equal(Path.Combine(_dir, "programa-ps3.pkg"), path);
        Assert.Equal(Body, File.ReadAllBytes(path));
        Assert.Equal([path], Directory.GetFiles(_dir));
        Assert.Equal(1.0, seen[^1]);
    }

    /// <summary>Delivers a little and then never again, without closing: what a stalled connection looks like.</summary>
    private sealed class Stalls : Stream
    {
        private bool _gave;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (!_gave) { _gave = true; buffer.Span[0] = 1; return 1; }
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Download_ThatStopsReceiving_GivesUp_AndLeavesNothing()
    {
        var source = new GitHubProgramSource(new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Stalls()) })))
            { IdleTimeout = TimeSpan.FromMilliseconds(150) };

        await Assert.ThrowsAsync<IOException>(() => source.DownloadAsync(Release(), _dir, null, default));

        Assert.Empty(Directory.GetFiles(_dir));
    }

    private sealed class NeverAnswers : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task Download_SiteThatTakesTheRequestAndSaysNothing_GivesUp()
    {
        var source = new GitHubProgramSource(new HttpClient(new NeverAnswers()) { Timeout = Timeout.InfiniteTimeSpan }) { IdleTimeout = TimeSpan.FromMilliseconds(100) };
        await Assert.ThrowsAsync<IOException>(() => source.DownloadAsync(Release(), _dir, null, default)).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private sealed class Collect(List<double> seen) : IProgress<double>
    {
        public void Report(double value) => seen.Add(value);
    }

    [Fact]
    public async Task Download_WrongSum_Refuses_AndDeletesWhatItDownloaded()
    {
        var changed = (byte[])Body.Clone();
        changed[100] ^= 0xFF;

        await Assert.ThrowsAsync<DownloadMismatchException>(() => Serving(changed).DownloadAsync(Release(), _dir, null, default));

        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Download_ShorterOrLongerThanAnnounced_Refuses_AndLeavesNothing()
    {
        await Assert.ThrowsAsync<DownloadMismatchException>(() => Serving(Body[..3000]).DownloadAsync(Release(), _dir, null, default));
        await Assert.ThrowsAsync<DownloadMismatchException>(() => Serving([.. Body, 1, 2, 3]).DownloadAsync(Release(), _dir, null, default));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Download_AddressNotTheAuthors_IsRefusedBeforeAnyRequest()
    {
        var server = new Server(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Body) });
        await Assert.ThrowsAsync<DownloadMismatchException>(() =>
            new GitHubProgramSource(new HttpClient(server)).DownloadAsync(Release(url: "https://example.com/programa-ps3.pkg"), _dir, null, default));
        Assert.Empty(server.Asked);
    }

    [Fact]
    public async Task Download_ABadOneNeverReplacesAGoodFileAlreadyThere()
    {
        var good = await Serving(Body).DownloadAsync(Release(), _dir, null, default);
        await Assert.ThrowsAsync<DownloadMismatchException>(() => Serving(Body[..10]).DownloadAsync(Release(), _dir, null, default));
        Assert.Equal(Body, File.ReadAllBytes(good));
    }

    [Fact]
    public async Task Download_Cancelled_LeavesNothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Serving(Body).DownloadAsync(Release(), _dir, null, cts.Token));
        Assert.False(Directory.Exists(_dir) && Directory.GetFiles(_dir).Length > 0);
    }
}
