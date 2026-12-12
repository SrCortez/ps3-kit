using System.Globalization;
using System.Net;
using System.Security.Cryptography;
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
        if (!program.CanDownload) throw new ReleaseLookupException(ReleaseProblem.NoSuitableFile, "este programa não é baixado pelo PS3 Kit");
        string? json;
        // Vários programas saem da mesma página de versões; uma consulta serve a todos. O GitHub dá 60 por hora a cada
        // endereço de internet, e uma consulta por programa gastava a cota em poucos cliques.
        lock (_pages) json = _pages.TryGetValue(program.Repo, out var kept) && Clock() - kept.At < PageLife ? kept.Json : null;
        if (json is not null)
            return Parse(program, json) ?? throw new ReleaseLookupException(ReleaseProblem.NoSuitableFile,
                "a última publicação do autor não tem um arquivo com soma publicada que o PS3 Kit reconheça");
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(LookupLimit);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{program.Repo}/releases/latest");
            request.Headers.UserAgent.ParseAdd("PS3Kit");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, cts.Token);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new ReleaseLookupException(ReleaseProblem.RateLimited, "o GitHub limitou as consultas deste endereço");
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new ReleaseLookupException(ReleaseProblem.NotFound, "a página de versões não foi encontrada");
            if (!response.IsSuccessStatusCode)
                throw new ReleaseLookupException(ReleaseProblem.Offline, $"o GitHub respondeu {(int)response.StatusCode}");
            json = await response.Content.ReadAsStringAsync(cts.Token);
            lock (_pages) _pages[program.Repo] = (Clock(), json);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ReleaseLookupException(ReleaseProblem.Offline, "sem resposta do GitHub", e);
        }
        return Parse(program, json) ?? throw new ReleaseLookupException(ReleaseProblem.NoSuitableFile,
            "a última publicação do autor não tem um arquivo com soma publicada que o PS3 Kit reconheça");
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
            throw new DownloadMismatchException("o endereço do arquivo não é da página de versões do autor");
        Directory.CreateDirectory(folder);
        var final = Path.Combine(folder, release.FileName);
        var part = final + ".part";
        var ok = false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, release.Url);
            request.Headers.UserAgent.ParseAdd("PS3Kit");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                int read;
                // Conexão que para de entregar sem fechar: sem isto o download ficaria esperando para sempre.
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    idle.CancelAfter(IdleTimeout);
                    try { read = await input.ReadAsync(buffer, idle.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new IOException("o download parou de receber dados");
                    }
                    if (read <= 0) break;
                    total += read;
                    // Mais do que o anunciado: para já, sem encher o disco.
                    if (total > release.Size) throw new DownloadMismatchException("o arquivo é maior do que a página do autor anuncia");
                    sha.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    progress?.Report((double)total / release.Size);
                }
            }
            if (total != release.Size) throw new DownloadMismatchException("o arquivo chegou incompleto");
            if (!string.Equals(Convert.ToHexStringLower(sha.GetHashAndReset()), release.Sha256, StringComparison.Ordinal))
                throw new DownloadMismatchException("a soma do arquivo baixado não confere com a publicada pelo autor");
            File.Move(part, final, overwrite: true);
            ok = true;
            return final;
        }
        finally
        {
            if (!ok) TryDelete(part);
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
