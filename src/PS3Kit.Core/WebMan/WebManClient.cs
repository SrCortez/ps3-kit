namespace PS3Kit.Core.WebMan;

public sealed class WebManClient : IWebMan
{
    private readonly HttpClient _http;
    private readonly string _host;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _refreshTimeout;

    public WebManClient(HttpClient http, string host) : this(http, host, null, null) { }

    internal WebManClient(HttpClient http, string host, TimeSpan? timeout, TimeSpan? refreshTimeout)
    {
        _http = http;
        _host = host.Trim().TrimEnd('/');
        _timeout = timeout ?? TimeSpan.FromSeconds(30);
        _refreshTimeout = refreshTimeout ?? TimeSpan.FromSeconds(120);
    }

    public async Task<WebManInfo?> ProbeAsync(CancellationToken ct)
    {
        try
        {
            var html = await RequestAsync("/cpursx.ps3", _timeout, ct);
            return PageParser.LooksLikeWebMan(html) ? PageParser.Info(html) : null;
        }
        catch (WebManUnreachableException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct)
    {
        var path = EscapePath(dir);
        if (!path.EndsWith('/')) path += "/";
        return PageParser.Listing(await RequestAsync(path, _timeout, ct));
    }

    public Task InstallAsync(string remotePath, CancellationToken ct) =>
        RequestAsync("/install.ps3" + EscapePath(remotePath), _timeout, ct);

    // Sem codificar "/" e ":": o webMAN 1.47.50e devolve 400 a "to=%2Fdev_hdd0…" (visto no PS3 real). A forma crua é a
    // dos scripts de 11/2026, que funcionaram; o nome do arquivo já vem escapado em url.AbsoluteUri.
    public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) =>
        RequestAsync($"/download.ps3?to={toDir}&url={url.AbsoluteUri}", _timeout, ct);

    public Task RefreshAsync(CancellationToken ct) => RequestAsync("/refresh.ps3", _refreshTimeout, ct);

    public Task DeleteAsync(string remotePath, CancellationToken ct) =>
        RequestAsync("/delete.ps3" + EscapePath(remotePath), _timeout, ct);

    public Task<string> GetAsync(string pathAndQuery, CancellationToken ct) =>
        RequestAsync(pathAndQuery.StartsWith('/') ? pathAndQuery : "/" + pathAndQuery, _timeout, ct);

    public Task<string> GetSlowAsync(string pathAndQuery, TimeSpan timeout, CancellationToken ct) =>
        RequestAsync(pathAndQuery.StartsWith('/') ? pathAndQuery : "/" + pathAndQuery, timeout > _timeout ? timeout : _timeout, ct);

    /// <summary>Escapa cada segmento do caminho remoto, mantendo as barras.</summary>
    private static string EscapePath(string path)
    {
        var p = path.StartsWith('/') ? path : "/" + path;
        return string.Join('/', p.Split('/').Select(Uri.EscapeDataString));
    }

    public async Task<byte[]?> ReadFileAsync(string remotePath, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        try
        {
            using var resp = await _http.GetAsync(new Uri($"http://{_host}{EscapePath(remotePath)}"), cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode ? await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false) : null;
        }
        catch (HttpRequestException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    private async Task<string> RequestAsync(string pathAndQuery, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            using var resp = await _http.GetAsync(new Uri($"http://{_host}{pathAndQuery}"), cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new WebManUnreachableException(Say.In($"webMAN respondeu {(int)resp.StatusCode} em {pathAndQuery}.", $"webMAN answered {(int)resp.StatusCode} at {pathAndQuery}.", $"webMAN respondió {(int)resp.StatusCode} en {pathAndQuery}."), statusCode: (int)resp.StatusCode);
            return await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException e)
        {
            throw new WebManUnreachableException(Say.In($"Sem resposta do PS3 em {_host}.", $"No answer from the PS3 at {_host}.", $"La PS3 no responde en {_host}."), e);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new WebManUnreachableException(Say.In($"Tempo esgotado falando com o PS3 em {_host}.", $"Timed out talking to the PS3 at {_host}.", $"Se agotó el tiempo de espera al comunicarse con la PS3 en {_host}."), e);
        }
    }
}
