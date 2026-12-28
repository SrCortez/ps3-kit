using System.Net;
using System.Text.Json;
using PS3Kit.Core.Net;
using PS3Kit.Core.Programs;

namespace PS3Kit.Core.Themes;

/// <summary>Um tema de PS3 do catálogo do ThemeLab PS, já conferido campo a campo.</summary>
/// <param name="Genre">O gênero no idioma pedido (ou no outro, se faltar).</param>
/// <param name="Sha256">A soma que o catálogo publica para o arquivo, em hexadecimal minúsculo.</param>
/// <param name="Checked">O catálogo diz que o tema já foi visto num console de verdade.</param>
/// <param name="Preview">A imagem de prévia, ou null se o catálogo não trouxer uma do próprio site.</param>
/// <param name="Page">A página do tema no site, ou null.</param>
public sealed record ThemeEntry(string Slug, string Name, string Author, string License, string? Version, string Genre, string Comment,
    bool MadeWithAi, bool Checked, string FileName, long Size, string Sha256, Uri Url, Uri? Preview, Uri? Page);

public enum CatalogProblem { Offline, NotFound, Unreadable, NewerFormat }

/// <summary>Não deu para ler o catálogo; <see cref="Problem"/> diz por quê.</summary>
public sealed class CatalogException(CatalogProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public CatalogProblem Problem { get; } = problem;
}

public interface IThemeSource
{
    /// <summary>Os temas de PS3 do catálogo. <paramref name="language"/>: "pt", "en" ou "es", para gênero e comentário.</summary>
    Task<IReadOnlyList<ThemeEntry>> ListAsync(string language, CancellationToken ct);

    /// <summary>A imagem de prévia, ou null se não houver ou não vier.</summary>
    Task<byte[]?> PreviewAsync(ThemeEntry theme, CancellationToken ct);

    /// <summary>Baixa para <paramref name="folder"/> conferindo tamanho e soma; devolve o caminho do arquivo conferido.</summary>
    Task<string> DownloadAsync(ThemeEntry theme, string folder, IProgress<double>? progress, CancellationToken ct);
}

/// <summary>As regras de leitura do <c>catalogo.json</c> do ThemeLab PS.</summary>
public static class ThemeCatalog
{
    /// <summary>O formato que este programa entende. Um número maior é de um catálogo mais novo do que o programa.</summary>
    public const int Format = 1;

    /// <summary>Um tema de PS3 passa pouco de 10 MB; acima deste teto o item é ignorado.</summary>
    public const long MaxBytes = 60L << 20;

    /// <summary>O endereço público do catálogo.</summary>
    public static readonly Uri Address = new("https://themelabps.pages.dev/catalogo.json");

    /// <summary>
    /// Os temas de PS3 que podem aparecer. Um item com campo faltando, de tipo errado ou fora das regras é pulado sem derrubar os
    /// outros; campo que o programa não conhece é ignorado. Regras de cada item: arquivo <c>.p3t</c> com nome simples; tamanho
    /// entre 1 byte e o teto; soma SHA-256 de 64 dígitos; endereço do arquivo no mesmo site do catálogo, por https; origem
    /// que não seja a PSN e, se o catálogo não disser a origem, licença declarada (na dúvida, fica de fora).
    /// </summary>
    /// <exception cref="CatalogException">O texto não é o catálogo, ou é de um formato mais novo.</exception>
    public static IReadOnlyList<ThemeEntry> Parse(string json, Uri catalog, string language)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new CatalogException(CatalogProblem.Unreadable, Say.In("o catálogo não pôde ser lido", "the catalogue could not be read", "no se pudo leer el catálogo"), e); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("formato", out var f) || !f.TryGetInt32(out var format)
                || !root.TryGetProperty("temas", out var themes) || themes.ValueKind != JsonValueKind.Array)
                throw new CatalogException(CatalogProblem.Unreadable, Say.In("o catálogo não tem o formato esperado", "the catalogue is not in the expected format", "el catálogo no tiene el formato esperado"));
            if (format > Format) throw new CatalogException(CatalogProblem.NewerFormat, Say.In("o catálogo é de um formato mais novo do que este programa", "the catalogue is in a newer format than this program", "el catálogo tiene un formato más nuevo que este programa"));

            var list = new List<ThemeEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in themes.EnumerateArray())
            {
                if (One(t, catalog, language) is { } entry && seen.Add(entry.FileName)) list.Add(entry);
            }
            return list;
        }
    }

    private static ThemeEntry? One(JsonElement t, Uri catalog, string language)
    {
        if (t.ValueKind != JsonValueKind.Object) return null;
        var slug = Text(t, "slug");
        var name = Text(t, "nome");
        if (string.IsNullOrWhiteSpace(slug) || string.IsNullOrWhiteSpace(name)) return null;
        if (!t.TryGetProperty("ps3", out var ps3) || ps3.ValueKind != JsonValueKind.Object) return null;

        var license = Text(t, "licenca")?.Trim() ?? "";
        var origin = Text(t, "origem")?.Trim();
        if (origin is null ? !DeclaresLicence(license) : origin.Length == 0 || IsPsn(origin)) return null;

        var file = Text(ps3, "arquivo");
        if (file is null || !file.EndsWith(".p3t", StringComparison.OrdinalIgnoreCase) || file.Length > 120
            || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file != Path.GetFileName(file) || file.StartsWith('.')) return null;
        if (!ps3.TryGetProperty("bytes", out var b) || !b.TryGetInt64(out var size) || size <= 0 || size > MaxBytes) return null;
        var sum = Text(ps3, "sha256")?.ToLowerInvariant();
        if (sum is null || sum.Length != 64 || !sum.All(Uri.IsHexDigit)) return null;
        if (SameSite(Text(ps3, "url"), catalog) is not { } url) return null;

        var author = Text(t, "autor")?.Trim();
        return new ThemeEntry(slug.Trim(), name.Trim(), string.IsNullOrEmpty(author) ? "" : author, license, Text(t, "versao")?.Trim(),
            Localized(t, "genero", language), Localized(t, "comentario", language), Flag(t, "ia"), Flag(ps3, "conferido"),
            file, size, sum, url, SameSite(Text(ps3, "previa"), catalog), SameSite(Text(t, "pagina"), catalog));
    }

    /// <summary>O endereço, se for do mesmo site do catálogo e pelo mesmo caminho seguro; senão null.</summary>
    internal static Uri? SameSite(string? address, Uri catalog) =>
        address is not null && Uri.TryCreate(address, UriKind.Absolute, out var u) && Allowed(u)
        && u.Scheme == catalog.Scheme && u.Port == catalog.Port && string.Equals(u.Host, catalog.Host, StringComparison.OrdinalIgnoreCase)
        && string.IsNullOrEmpty(u.UserInfo) ? u : null;

    /// <summary>Só https; http só para este próprio computador (ensaio do catálogo antes de publicar).</summary>
    public static bool Allowed(Uri u) => u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback);

    private static bool IsPsn(string origin) =>
        origin.Contains("psn", StringComparison.OrdinalIgnoreCase) || origin.Contains("playstation", StringComparison.OrdinalIgnoreCase)
        || origin.Contains("sony", StringComparison.OrdinalIgnoreCase) || origin.Contains("oficial", StringComparison.OrdinalIgnoreCase)
        || origin.Contains("official", StringComparison.OrdinalIgnoreCase);

    private static bool DeclaresLicence(string license) =>
        license.Length > 0 && !license.Contains("sem informa", StringComparison.OrdinalIgnoreCase) && !license.Contains("desconhec", StringComparison.OrdinalIgnoreCase)
        && !license.Contains("unknown", StringComparison.OrdinalIgnoreCase);

    private static string Localized(JsonElement t, string name, string language)
    {
        if (!t.TryGetProperty(name, out var v)) return "";
        if (v.ValueKind == JsonValueKind.String) return v.GetString()?.Trim() ?? "";
        if (v.ValueKind != JsonValueKind.Object) return "";
        return (Text(v, language) ?? Text(v, "pt") ?? Text(v, "en") ?? "").Trim();
    }

    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// O catálogo do ThemeLab PS na internet. Nada do usuário vai no pedido. O tema baixado nunca é aberto neste computador: é
/// conferido e deixado numa pasta, para a fila enviar ao PS3.
/// </summary>
public sealed class ThemeLabSource : IThemeSource
{
    /// <summary>O catálogo e a prévia são pequenos; quem responder com mais do que isto não é lido.</summary>
    public const int MaxCatalogBytes = 2 << 20;
    public const int MaxPreviewBytes = 2 << 20;

    private static readonly TimeSpan LookupLimit = TimeSpan.FromSeconds(15);

    /// <summary>Por quanto tempo a resposta do catálogo vale sem perguntar de novo.</summary>
    public static readonly TimeSpan CatalogLife = TimeSpan.FromMinutes(10);

    private readonly HttpClient _http;
    private readonly Uri _catalog;
    private (DateTime At, string Json)? _kept;
    // Um pedido por vez ao site: o download de um tema não disputa a conexão com as prévias que ainda estão chegando.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    public ThemeLabSource(HttpClient http, Uri? catalog = null)
    {
        _http = http;
        _catalog = catalog ?? ThemeCatalog.Address;
        if (!ThemeCatalog.Allowed(_catalog)) throw new ArgumentException(Say.In("o catálogo tem de estar em https", "the catalogue must be on https", "el catálogo tiene que estar en https"), nameof(catalog));
    }

    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>O relógio, trocável nos testes.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    public async Task<IReadOnlyList<ThemeEntry>> ListAsync(string language, CancellationToken ct)
    {
        if (_kept is { } kept && Clock() - kept.At < CatalogLife) return ThemeCatalog.Parse(kept.Json, _catalog, language);
        string json;
        try
        {
            var bytes = await GetSmallAsync(_catalog, MaxCatalogBytes, ct)
                ?? throw new CatalogException(CatalogProblem.Unreadable, Say.In("o catálogo é maior do que o esperado", "the catalogue is larger than expected", "el catálogo es más grande de lo esperado"));
            json = System.Text.Encoding.UTF8.GetString(bytes);
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            throw new CatalogException(CatalogProblem.NotFound, Say.In("o catálogo não foi encontrado", "the catalogue was not found", "no se encontró el catálogo"), e);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new CatalogException(CatalogProblem.Offline, Say.In("sem resposta do site de temas", "no answer from the themes site", "el sitio de temas no responde"), e);
        }
        var list = ThemeCatalog.Parse(json, _catalog, language);
        _kept = (Clock(), json);   // só fica guardado o que foi lido inteiro
        return list;
    }

    public async Task<byte[]?> PreviewAsync(ThemeEntry theme, CancellationToken ct)
    {
        if (theme.Preview is not { } address || ThemeCatalog.SameSite(address.AbsoluteUri, _catalog) is null) return null;
        try { return await GetSmallAsync(address, MaxPreviewBytes, ct); }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    public Task<string> DownloadAsync(ThemeEntry theme, string folder, IProgress<double>? progress, CancellationToken ct)
    {
        // Conferido de novo aqui: quem chama pode ter montado o registro à mão.
        if (ThemeCatalog.SameSite(theme.Url.AbsoluteUri, _catalog) is null || theme.Size is <= 0 or > ThemeCatalog.MaxBytes
            || !theme.FileName.EndsWith(".p3t", StringComparison.OrdinalIgnoreCase) || theme.FileName != Path.GetFileName(theme.FileName))
            throw new DownloadMismatchException(Say.In("o endereço do arquivo não é do site do catálogo", "the file's address is not on the catalogue's site", "la dirección del archivo no pertenece al sitio del catálogo"));
        return Gated();

        async Task<string> Gated()
        {
            await _oneAtATime.WaitAsync(ct);
            try { return await VerifiedDownload.ToFileAsync(_http, theme.Url, folder, theme.FileName, theme.Size, theme.Sha256, IdleTimeout, progress, ct); }
            finally { _oneAtATime.Release(); }
        }
    }

    /// <summary>O corpo da resposta, ou null se passar de <paramref name="max"/>. Lança nas falhas de rede e de estado.</summary>
    private async Task<byte[]?> GetSmallAsync(Uri address, int max, CancellationToken ct)
    {
        await _oneAtATime.WaitAsync(ct);
        try { return await GetSmallOnceAsync(address, max, ct); }
        finally { _oneAtATime.Release(); }
    }

    private async Task<byte[]?> GetSmallOnceAsync(Uri address, int max, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LookupLimit);
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.ParseAdd("PS3Kit");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > max) return null;
        await using var input = await response.Content.ReadAsStreamAsync(cts.Token);
        using var kept = new MemoryStream();
        var buffer = new byte[1 << 14];
        int read;
        while ((read = await input.ReadAsync(buffer, cts.Token)) > 0)
        {
            if (kept.Length + read > max) return null;
            kept.Write(buffer, 0, read);
        }
        return kept.ToArray();
    }
}
