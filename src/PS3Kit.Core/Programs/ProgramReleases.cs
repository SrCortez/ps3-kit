using System.Globalization;
using System.Net;
using System.Text.Json;

namespace PS3Kit.Core.Programs;

/// <summary>O arquivo de um programa na última publicação do autor.</summary>
/// <param name="Version">O que o autor chama de versão (nome da publicação; se vazio, a etiqueta).</param>
/// <param name="Sha256">A soma que o GitHub publica para o arquivo, em hexadecimal minúsculo.</param>
public sealed record ProgramRelease(Ps3Program Program, string Version, string FileName, Uri Url, long Size, string Sha256, DateTime? Published);

public enum ReleaseProblem { Offline, RateLimited, NotFound, NoSuitableFile }

/// <summary>Não deu para saber a última versão; <see cref="Problem"/> diz por quê.</summary>
public sealed class ReleaseLookupException(ReleaseProblem problem, string message, Exception? inner = null) : Exception(message, inner)
{
    public ReleaseProblem Problem { get; } = problem;
}

/// <summary>O arquivo baixado não é o que a página do autor anuncia (tamanho ou soma). O arquivo já foi apagado.</summary>
public sealed class DownloadMismatchException(string message) : Exception(message);

public interface IProgramSource
{
    Task<ProgramRelease> LatestAsync(Ps3Program program, CancellationToken ct);

    /// <summary>Baixa para <paramref name="folder"/> conferindo tamanho e soma; devolve o caminho do arquivo conferido.</summary>
    Task<string> DownloadAsync(ProgramRelease release, string folder, IProgress<double>? progress, CancellationToken ct);
}

/// <summary>
/// A página de versões do autor no GitHub. Nada do usuário vai no pedido. O que baixa nunca é executado neste computador:
/// só é conferido e deixado numa pasta, para a fila enviar ao PS3.
/// </summary>
public sealed class GitHubProgramSource(HttpClient http) : IProgramSource
{
    public const long MaxBytes = 300L << 20;

    /// <summary>Quanto tempo o download espera sem chegar nenhum byte antes de desistir.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LookupLimit = TimeSpan.FromSeconds(10);

    /// <summary>Por quanto tempo a resposta de uma página de versões vale sem perguntar de novo.</summary>
    public static readonly TimeSpan PageLife = TimeSpan.FromMinutes(10);
    private readonly Dictionary<string, (DateTime At, string Json)> _pages = new(StringComparer.Ordinal);

    /// <summary>O relógio, trocável nos testes.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    public async Task<ProgramRelease> LatestAsync(Ps3Program program, CancellationToken ct)
    {
        if (!program.CanDownload) throw new ReleaseLookupException(ReleaseProblem.NoSuitableFile, Say.In("este programa não é baixado pelo PS3 Kit", "PS3 Kit does not download this program", "PS3 Kit no descarga este programa"));
        string? json;
        // Vários programas saem da mesma página de versões; uma consulta serve a todos. O GitHub dá 60 por hora a cada
        // endereço de internet, e uma consulta por programa gastava a cota em poucos cliques.
        lock (_pages) json = _pages.TryGetValue(program.Repo, out var kept) && Clock() - kept.At < PageLife ? kept.Json : null;
        if (json is not null)
            return Parse(program, json) ?? throw new ReleaseLookupException(ReleaseProblem.NoSuitableFile,
                Say.In("a última publicação do autor não tem um arquivo com soma publicada que o PS3 Kit reconheça", "the author's latest release has no file with a published checksum that PS3 Kit recognises", "la última publicación del autor no tiene un archivo con suma de verificación que PS3 Kit reconozca"));
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(LookupLimit);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{program.Repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("PS3Kit");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, cts.Token);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new ReleaseLookupException(ReleaseProblem.RateLimited, Say.In("o GitHub limitou as consultas deste endereço", "GitHub limited the requests from this address", "GitHub limitó las consultas desde esta dirección"));
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new ReleaseLookupException(ReleaseProblem.NotFound, Say.In("a página de versões não foi encontrada", "the releases page was not found", "no se encontró la página de versiones"));
            if (!response.IsSuccessStatusCode)
                throw new ReleaseLookupException(ReleaseProblem.Offline, $"o GitHub respondeu {(int)response.StatusCode}");
            json = await response.Content.ReadAsStringAsync(cts.Token);
            lock (_pages) _pages[program.Repo] = (Clock(), json);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ReleaseLookupException(ReleaseProblem.Offline, Say.In("sem resposta do GitHub", "no answer from GitHub", "GitHub no responde"), e);
        }
        return Parse(program, json) ?? throw new ReleaseLookupException(ReleaseProblem.NoSuitableFile,
            Say.In("a última publicação do autor não tem um arquivo com soma publicada que o PS3 Kit reconheça", "the author's latest release has no file with a published checksum that PS3 Kit recognises", "la última publicación del autor no tiene un archivo con suma de verificación que PS3 Kit reconozca"));
    }

    /// <summary>
    /// O arquivo certo da publicação, ou null. Exige: não ser prévia; nome que casa com o padrão do programa; endereço dentro da
    /// página de versões do próprio autor; soma SHA-256 publicada; tamanho entre 1 byte e o teto.
    /// </summary>
    public static ProgramRelease? Parse(Ps3Program program, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (Flag(root, "prerelease") || Flag(root, "draft")) return null;
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            var version = Text(root, "name") is { Length: > 0 } n ? n : Text(root, "tag_name");
            if (string.IsNullOrWhiteSpace(version)) return null;
            DateTime? published = DateTime.TryParse(Text(root, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var p) ? p : null;

            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) continue;
                var name = Text(asset, "name");
                var url = Text(asset, "browser_download_url");
                var digest = Text(asset, "digest");
                if (name is null || url is null || digest is null || !program.Matches(name)) continue;
                if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                if (!url.StartsWith(program.DownloadPrefix, StringComparison.Ordinal) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
                if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) continue;
                var sum = digest["sha256:".Length..].ToLowerInvariant();
                if (sum.Length != 64 || !sum.All(Uri.IsHexDigit)) continue;
                if (!asset.TryGetProperty("size", out var s) || !s.TryGetInt64(out var size) || size <= 0 || size > MaxBytes) continue;
                return new ProgramRelease(program, version.Trim(), name, uri, size, sum, published);
            }
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task<string> DownloadAsync(ProgramRelease release, string folder, IProgress<double>? progress, CancellationToken ct)
    {
        // Conferido de novo aqui: quem chama pode ter montado o registro à mão.
        if (!release.Url.AbsoluteUri.StartsWith(release.Program.DownloadPrefix, StringComparison.Ordinal) || release.Size is <= 0 or > MaxBytes)
            throw new DownloadMismatchException(Say.In("o endereço do arquivo não é da página de versões do autor", "the file's address is not on the author's releases page", "la dirección del archivo no pertenece a la página de versiones del autor"));
        return await Net.VerifiedDownload.ToFileAsync(http, release.Url, folder, release.FileName, release.Size, release.Sha256, IdleTimeout,
            progress, ct);
    }

    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
