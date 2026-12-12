namespace PS3Kit.Core.WebMan;

/// <summary>
/// Falha ao falar com o webMAN: sem conexão, tempo esgotado ou, quando <see cref="StatusCode"/> tem valor, o PS3 respondeu
/// mas recusou o pedido com esse código HTTP.
/// </summary>
public sealed class WebManUnreachableException : Exception
{
    public WebManUnreachableException(string message, Exception? inner = null, int? statusCode = null) : base(message, inner)
    {
        StatusCode = statusCode;
    }

    /// <summary>Código HTTP da recusa; null quando não houve resposta.</summary>
    public int? StatusCode { get; }
}

public interface IWebMan
{
    /// <summary>Lê /cpursx.ps3; null se o PS3 não responde.</summary>
    Task<WebManInfo?> ProbeAsync(CancellationToken ct);
    Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct);
    /// <summary>GET /install.ps3{remotePath}</summary>
    Task InstallAsync(string remotePath, CancellationToken ct);
    /// <summary>GET /download.ps3?to=..&amp;url=..</summary>
    Task DownloadAsync(string toDir, Uri url, CancellationToken ct);
    Task RefreshAsync(CancellationToken ct);
    Task DeleteAsync(string remotePath, CancellationToken ct);
    /// <summary>Estado do console agora (temperaturas, ventoinha, espaço, atividade); null se o webMAN não responde.</summary>
    async Task<ConsoleStatus?> StatusAsync(CancellationToken ct)
    {
        try { return PageParser.Status(await GetAsync("/cpursx.ps3", ct)); }
        catch (WebManUnreachableException) { return null; }
    }

    /// <summary>Pedido genérico a um comando do webMAN (ex. "/netstatus.ps3?ftp"); devolve a página de resposta.</summary>
    Task<string> GetAsync(string pathAndQuery, CancellationToken ct);

    /// <summary>O mesmo pedido, para comando que demora (a soma de um arquivo grande): espera até <paramref name="timeout"/>.</summary>
    Task<string> GetSlowAsync(string pathAndQuery, TimeSpan timeout, CancellationToken ct) => GetAsync(pathAndQuery, ct);

    /// <summary>O conteúdo de um arquivo pequeno do console, byte a byte (o webMAN serve o arquivo no próprio caminho); null se não der.</summary>
    Task<byte[]?> ReadFileAsync(string remotePath, CancellationToken ct) => Task.FromResult<byte[]?>(null);
}
