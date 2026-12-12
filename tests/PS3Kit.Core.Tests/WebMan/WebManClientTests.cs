using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.WebMan;

public class WebManClientTests
{
    private static WebManClient Client(FakeHttpHandler h, TimeSpan? timeout = null) =>
        new(new HttpClient(h), "192.168.0.50", timeout, null);

    [Fact]
    public async Task Install_EscapesSegments()
    {
        var h = new FakeHttpHandler().On("/install.ps3/dev_hdd0/packages/Jogo%20%C3%A9.pkg", "ok");
        await Client(h).InstallAsync("/dev_hdd0/packages/Jogo é.pkg", CancellationToken.None);
        Assert.Equal("/install.ps3/dev_hdd0/packages/Jogo%20%C3%A9.pkg", Assert.Single(h.Requests).AbsolutePath);
    }

    [Fact]
    public async Task Probe_Timeout_ReturnsNull()
    {
        var h = new FakeHttpHandler().On("/cpursx.ps3", async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage();
        });
        Assert.Null(await Client(h, TimeSpan.FromMilliseconds(50)).ProbeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Probe_ParsesInfo()
    {
        var h = new FakeHttpHandler().On("/cpursx.ps3", "webMAN MOD 1.47.45 HDD: 230.5 GB");
        var info = await Client(h).ProbeAsync(CancellationToken.None);
        Assert.Equal("1.47.45", info!.Version);
        Assert.Equal(230.5, info.FreeGb);
    }

    [Fact]
    public async Task Probe_NotWebMan_ReturnsNull()
    {
        var h = new FakeHttpHandler().On("/cpursx.ps3", "<html><title>Web-Based Configurator</title></html>");
        Assert.Null(await Client(h).ProbeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Download_BuildsQuery()
    {
        var h = new FakeHttpHandler().On("/download.ps3", "ok");
        await Client(h).DownloadAsync("/dev_hdd0/packages", new Uri("http://exemplo.local/a b.pkg"), CancellationToken.None);
        Assert.Equal("?to=/dev_hdd0/packages&url=http://exemplo.local/a%20b.pkg", Assert.Single(h.Requests).Query);
    }

    [Fact]
    public async Task List_ParsesEntries()
    {
        var h = new FakeHttpHandler().On("/dev_hdd0/packages/", "<a href=\"/dev_hdd0/packages/Sub/\">Sub</a>");
        var list = await Client(h).ListAsync("/dev_hdd0/packages", CancellationToken.None);
        var e = Assert.Single(list);
        Assert.True(e.IsFolder);
    }

    [Fact]
    public async Task HttpError_KeepsStatusCode()
    {
        var h = new FakeHttpHandler().On("/install.ps3/dev_hdd0/packages/a.pkg", _ => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest)));
        var ex = await Assert.ThrowsAsync<WebManUnreachableException>(() => Client(h).InstallAsync("/dev_hdd0/packages/a.pkg", CancellationToken.None));
        Assert.Equal(400, ex.StatusCode);
    }

    [Fact]
    public async Task List_Unreachable_Throws()
    {
        var h = new FakeHttpHandler().On("/dev_hdd0/", _ => throw new HttpRequestException("sem rota"));
        var ex = await Assert.ThrowsAsync<WebManUnreachableException>(() => Client(h).ListAsync("/dev_hdd0", CancellationToken.None));
        Assert.IsType<HttpRequestException>(ex.InnerException);
        Assert.Null(ex.StatusCode);
    }

    [Fact]
    public async Task Refresh_CallerCancel_Propagates()
    {
        var h = new FakeHttpHandler().On("/refresh.ps3", async ct => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(); });
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(h).RefreshAsync(cts.Token));
    }

    [Fact]
    public async Task Delete_EscapesAndCalls()
    {
        var h = new FakeHttpHandler().On("/delete.ps3/dev_hdd0/packages/a%20b.pkg", "ok");
        await Client(h).DeleteAsync("/dev_hdd0/packages/a b.pkg", CancellationToken.None);
        Assert.Single(h.Requests);
    }
}
