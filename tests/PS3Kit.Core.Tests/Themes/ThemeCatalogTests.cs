using System.Net;
using System.Security.Cryptography;
using PS3Kit.Core.Programs;
using PS3Kit.Core.Themes;

namespace PS3Kit.Core.Tests.Themes;

public sealed class ThemeCatalogTests : IDisposable
{
    private static readonly Uri Catalog = new("https://temas.example/catalogo.json");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-temas-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Body = Enumerable.Range(0, 7000).Select(i => (byte)(i * 3)).ToArray();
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

    /// <summary>One theme the way the site publishes it; each argument swaps one field (null = leave the field out).</summary>
    private static string Theme(string slug = "exemplo", string? file = "Exemplo.p3t", string? url = "https://temas.example/arquivos/Exemplo.p3t",
        long size = 7000, string? sum = null, string? license = "CC BY 4.0", string? origin = null, string extra = "") => $$"""
        {"slug":"{{slug}}","numero":1,"nome":"Tema de Exemplo","autor":"Fulano","autorLink":null,
         "genero":{"pt":"Cidade","en":"City"},"comentario":{"pt":"Um beco na chuva.","en":"An alley in the rain."},
         {{(license is null ? "" : $"\"licenca\":\"{license}\",")}}{{(origin is null ? "" : $"\"origem\":\"{origin}\",")}}
         "versao":"1.1","data":"2026-12-13","ia":true,"cor":"#FF2D95","cartela":["#5D224D"],{{extra}}
         "pagina":"https://temas.example/tema/{{slug}}/",
         "ps3":{ {{(file is null ? "" : $"\"arquivo\":\"{file}\",")}}"bytes":{{size}},"sha256":"{{sum ?? Sum}}","conferido":false,
                {{(url is null ? "" : $"\"url\":\"{url}\",")}}"previa":"https://temas.example/amostras/{{slug}}/ps3.jpg"},
         "ps2":{"arquivo":"thm_Exemplo.zip","bytes":10,"sha256":"{{Sum}}","conferido":false,"pasta":"thm_Exemplo"} }
        """;

    private static string Json(params string[] themes) => $$"""{"formato":1,"temas":[{{string.Join(",", themes)}}]}""";

    [Fact]
    public void Parse_ReadsATheme_InTheLanguageAsked()
    {
        var t = Assert.Single(ThemeCatalog.Parse(Json(Theme()), Catalog, "pt"));
        Assert.Equal(("exemplo", "Tema de Exemplo", "Fulano", "CC BY 4.0", "1.1"), (t.Slug, t.Name, t.Author, t.License, t.Version));
        Assert.Equal(("Cidade", "Um beco na chuva.", true, false), (t.Genre, t.Comment, t.MadeWithAi, t.Checked));
        Assert.Equal(("Exemplo.p3t", 7000L, Sum), (t.FileName, t.Size, t.Sha256));
        Assert.Equal("https://temas.example/arquivos/Exemplo.p3t", t.Url.AbsoluteUri);
        Assert.Equal("https://temas.example/amostras/exemplo/ps3.jpg", t.Preview!.AbsoluteUri);
        Assert.Equal("https://temas.example/tema/exemplo/", t.Page!.AbsoluteUri);

        Assert.Equal("City", Assert.Single(ThemeCatalog.Parse(Json(Theme()), Catalog, "en")).Genre);
    }

    [Theory]
    [InlineData("https://outro.example/arquivos/Exemplo.p3t")]          // another site
    [InlineData("https://temas.example.outro.example/Exemplo.p3t")]
    [InlineData("http://temas.example/arquivos/Exemplo.p3t")]           // not https
    [InlineData("https://fulano@temas.example/arquivos/Exemplo.p3t")]   // a login inside the address
    [InlineData("https://temas.example:8443/arquivos/Exemplo.p3t")]     // another door of the same machine
    [InlineData("/arquivos/Exemplo.p3t")]
    [InlineData(null)]
    public void Parse_LeavesOut_AFileThatIsNotOnTheCatalogsOwnSite(string? url) =>
        Assert.Empty(ThemeCatalog.Parse(Json(Theme(url: url)), Catalog, "pt"));

    [Theory]
    [InlineData("Exemplo.pkg")]
    [InlineData("Exemplo.p3t.exe")]
    [InlineData("..\\\\Exemplo.p3t")]
    [InlineData("pasta/Exemplo.p3t")]
    [InlineData(".p3t")]
    [InlineData(null)]
    public void Parse_LeavesOut_AFileNameThatIsNotAPlainTheme(string? file) =>
        Assert.Empty(ThemeCatalog.Parse(Json(Theme(file: file)), Catalog, "pt"));

    [Fact]
    public void Parse_LeavesOut_BadSizeOrSum_AndKeepsTheGoodOnes()
    {
        var list = ThemeCatalog.Parse(Json(
            Theme("zero", "Zero.p3t", size: 0),
            Theme("enorme", "Enorme.p3t", size: ThemeCatalog.MaxBytes + 1),
            Theme("curta", "Curta.p3t", sum: "abc"),
            Theme("letras", "Letras.p3t", sum: new string('z', 64)),
            Theme("boa", "Boa.p3t"),
            "42", "{\"slug\":\"sem-ps3\",\"nome\":\"Sem PS3\",\"licenca\":\"CC0\"}"), Catalog, "pt");
        Assert.Equal("boa", Assert.Single(list).Slug);
    }

    [Theory]
    [InlineData("PSN", false)]
    [InlineData("oficial da PlayStation Store", false)]
    [InlineData("", false)]
    [InlineData("proprio", true)]
    [InlineData("comunidade", true)]
    public void Parse_Origin_ThemesFromThePsnStayOut(string origin, bool shown) =>
        Assert.Equal(shown ? 1 : 0, ThemeCatalog.Parse(Json(Theme(origin: origin)), Catalog, "pt").Count);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sem informação")]
    public void Parse_WithNoOrigin_AThemeWithNoDeclaredLicenceStaysOut(string? license) =>
        Assert.Empty(ThemeCatalog.Parse(Json(Theme(license: license)), Catalog, "pt"));

    [Fact]
    public void Parse_UnknownFields_AreIgnored_AndARepeatedFileAppearsOnce()
    {
        var list = ThemeCatalog.Parse(Json(Theme(extra: "\"campoNovo\":{\"a\":[1,2]},"), Theme("repetido")), Catalog, "pt");
        Assert.Equal("exemplo", Assert.Single(list).Slug);
    }

    [Theory]
    [InlineData("isto não é json", CatalogProblem.Unreadable)]
    [InlineData("[]", CatalogProblem.Unreadable)]
    [InlineData("{\"temas\":[]}", CatalogProblem.Unreadable)]
    [InlineData("{\"formato\":1,\"temas\":{}}", CatalogProblem.Unreadable)]
    [InlineData("{\"formato\":2,\"temas\":[]}", CatalogProblem.NewerFormat)]
    public void Parse_NotTheCatalog_SaysWhy(string json, CatalogProblem problem) =>
        Assert.Equal(problem, Assert.Throws<CatalogException>(() => ThemeCatalog.Parse(json, Catalog, "pt")).Problem);

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
    private static HttpResponseMessage Ok(string body) => Ok(System.Text.Encoding.UTF8.GetBytes(body));

    [Fact]
    public async Task List_AsksTheSiteOnce_AndAgainOnlyAfterTheAnswerExpires()
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var server = new Server(_ => Ok(Json(Theme())));
        var source = new ThemeLabSource(new HttpClient(server), Catalog) { Clock = () => now };

        Assert.Single(await source.ListAsync("pt", CancellationToken.None));
        Assert.Single(await source.ListAsync("en", CancellationToken.None));
        Assert.Equal([Catalog.AbsoluteUri], server.Asked);

        now += ThemeLabSource.CatalogLife + TimeSpan.FromSeconds(1);
        await source.ListAsync("pt", CancellationToken.None);
        Assert.Equal(2, server.Asked.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, CatalogProblem.NotFound)]
    [InlineData(HttpStatusCode.ServiceUnavailable, CatalogProblem.Offline)]
    [InlineData(HttpStatusCode.Found, CatalogProblem.Offline)]   // a redirect is not followed by this source's own rules
    public async Task List_SiteDown_SaysWhy_AndKeepsNothing(HttpStatusCode status, CatalogProblem problem)
    {
        var up = false;
        var server = new Server(_ => up ? Ok(Json(Theme())) : new HttpResponseMessage(status));
        var source = new ThemeLabSource(new HttpClient(server), Catalog);
        Assert.Equal(problem, (await Assert.ThrowsAsync<CatalogException>(() => source.ListAsync("pt", CancellationToken.None))).Problem);
        up = true;
        Assert.Single(await source.ListAsync("pt", CancellationToken.None));
    }

    [Fact]
    public async Task List_NoAnswerAtAll_IsOffline_AndAnOversizedAnswerIsNotRead()
    {
        var source = new ThemeLabSource(new HttpClient(new Server(_ => throw new HttpRequestException("sem rede"))), Catalog);
        Assert.Equal(CatalogProblem.Offline, (await Assert.ThrowsAsync<CatalogException>(() => source.ListAsync("pt", CancellationToken.None))).Problem);

        var big = new ThemeLabSource(new HttpClient(new Server(_ => Ok(new byte[ThemeLabSource.MaxCatalogBytes + 1]))), Catalog);
        Assert.Equal(CatalogProblem.Unreadable, (await Assert.ThrowsAsync<CatalogException>(() => big.ListAsync("pt", CancellationToken.None))).Problem);
    }

    [Fact]
    public void Source_RefusesACatalogThatIsNotHttps_ExceptOnThisComputer()
    {
        Assert.Throws<ArgumentException>(() => new ThemeLabSource(new HttpClient(), new Uri("http://temas.example/catalogo.json")));
        _ = new ThemeLabSource(new HttpClient(), new Uri("http://localhost:4321/catalogo.json"));
        Assert.Equal("https", ThemeCatalog.Address.Scheme);
    }

    private async Task<(ThemeLabSource Source, ThemeEntry Theme, Server Server)> ReadyAsync(byte[] file, long size = 7000)
    {
        var server = new Server(r => r.RequestUri!.AbsolutePath.EndsWith(".json") ? Ok(Json(Theme(size: size)))
            : r.RequestUri.AbsolutePath.EndsWith(".jpg") ? Ok(new byte[] { 0xFF, 0xD8, 1, 2 }) : Ok(file));
        var source = new ThemeLabSource(new HttpClient(server), Catalog);
        return (source, Assert.Single(await source.ListAsync("pt", CancellationToken.None)), server);
    }

    [Fact]
    public async Task Download_ChecksSizeAndSum_AndLeavesTheFileWithItsName()
    {
        var (source, theme, _) = await ReadyAsync(Body);
        var seen = new List<double>();
        var path = await source.DownloadAsync(theme, _dir, new SyncProgress(seen.Add), CancellationToken.None);

        Assert.Equal(Path.Combine(_dir, "Exemplo.p3t"), path);
        Assert.Equal(Body, File.ReadAllBytes(path));
        Assert.Equal(1.0, seen[^1]);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    [Fact]
    public async Task Download_WrongSum_TooShort_OrTooLong_IsRefused_AndNothingIsLeft()
    {
        var swapped = Body.ToArray();
        swapped[10] ^= 0xFF;
        foreach (var file in new[] { swapped, Body[..6000], [.. Body, 1] })
        {
            var (source, theme, _) = await ReadyAsync(file);
            await Assert.ThrowsAsync<DownloadMismatchException>(() => source.DownloadAsync(theme, _dir, null, CancellationToken.None));
            Assert.Empty(Directory.Exists(_dir) ? Directory.GetFiles(_dir) : []);
        }
    }

    [Fact]
    public async Task Download_ConnectionDropsOnce_TriesAgain_TwiceGivesUp_AndAnAnswerOfTheSiteIsNotRetried()
    {
        var theme = Assert.Single(ThemeCatalog.Parse(Json(Theme()), Catalog, "pt"));
        var calls = 0;
        var once = new ThemeLabSource(new HttpClient(new Server(_ => ++calls == 1 ? throw new HttpRequestException("conexão anulada") : Ok(Body))), Catalog);
        Assert.Equal(Body, File.ReadAllBytes(await once.DownloadAsync(theme, _dir, null, CancellationToken.None)));
        Assert.Equal(2, calls);

        calls = 0;
        var always = new ThemeLabSource(new HttpClient(new Server(_ => { calls++; throw new HttpRequestException("conexão anulada"); })), Catalog);
        await Assert.ThrowsAsync<HttpRequestException>(() => always.DownloadAsync(theme, _dir, null, CancellationToken.None));
        Assert.Equal(2, calls);

        calls = 0;
        var gone = new ThemeLabSource(new HttpClient(new Server(_ => { calls++; return new HttpResponseMessage(HttpStatusCode.NotFound); })), Catalog);
        await Assert.ThrowsAsync<HttpRequestException>(() => gone.DownloadAsync(theme, _dir, null, CancellationToken.None));
        Assert.Equal(1, calls);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
    }

    [Fact]
    public async Task Download_AndPreview_RefuseAnAddressFromAnotherSite_WithoutAskingIt()
    {
        var (source, theme, server) = await ReadyAsync(Body);
        var asked = server.Asked.Count;
        var other = theme with { Url = new Uri("https://outro.example/Exemplo.p3t"), Preview = new Uri("https://outro.example/x.jpg") };

        await Assert.ThrowsAsync<DownloadMismatchException>(() => source.DownloadAsync(other, _dir, null, CancellationToken.None));
        await Assert.ThrowsAsync<DownloadMismatchException>(() => source.DownloadAsync(theme with { FileName = "..\\Exemplo.p3t" }, _dir, null, CancellationToken.None));
        Assert.Null(await source.PreviewAsync(other, CancellationToken.None));
        Assert.Equal(asked, server.Asked.Count);
    }

    [Fact]
    public async Task Preview_ComesFromTheSite_AndAFailureIsJustNoImage()
    {
        var (source, theme, _) = await ReadyAsync(Body);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 1, 2 }, await source.PreviewAsync(theme, CancellationToken.None));

        var down = new ThemeLabSource(new HttpClient(new Server(_ => new HttpResponseMessage(HttpStatusCode.NotFound))), Catalog);
        Assert.Null(await down.PreviewAsync(theme, CancellationToken.None));
        Assert.Null(await source.PreviewAsync(theme with { Preview = null }, CancellationToken.None));
    }
}
