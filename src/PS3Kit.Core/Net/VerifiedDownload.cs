using System.Security.Cryptography;
using PS3Kit.Core.Programs;

namespace PS3Kit.Core.Net;

/// <summary>
/// Baixa um arquivo da internet para o disco conferindo tamanho e soma SHA-256. Enquanto baixa, o arquivo tem ".part" no nome;
/// só ganha o nome final depois de conferido, e o parcial é apagado em qualquer falha. Nada do que baixa é executado.
/// </summary>
public static class VerifiedDownload
{
    /// <param name="size">O tamanho anunciado; um byte a mais ou a menos é recusa.</param>
    /// <param name="sha256">A soma anunciada, em hexadecimal minúsculo.</param>
    /// <param name="idle">Quanto tempo espera sem chegar nenhum byte antes de desistir.</param>
    /// <summary>Quantas vezes o download é tentado quando a conexão cai (arquivo errado nunca é tentado de novo).</summary>
    public const int Attempts = 2;

    public static async Task<string> ToFileAsync(HttpClient http, Uri url, string folder, string fileName, long size, string sha256,
        TimeSpan idle, IProgress<double>? progress, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            // Uma conexão guardada que o site já tinha fechado falha no primeiro pedido; a segunda tentativa abre outra.
            try { return await OnceAsync(http, url, folder, fileName, size, sha256, idle, progress, ct); }
            catch (Exception e) when (e is HttpRequestException { StatusCode: null } or IOException && attempt < Attempts && !ct.IsCancellationRequested) { }
        }
    }

    private static async Task<string> OnceAsync(HttpClient http, Uri url, string folder, string fileName, long size, string sha256,
        TimeSpan idle, IProgress<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        var final = Path.Combine(folder, fileName);
        var part = final + ".part";
        var ok = false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("PS3Kit");
            // Site que aceita e não responde, ou conexão que para de entregar sem fechar: sem isto a espera não teria fim.
            using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stalled.CancelAfter(idle);
            HttpResponseMessage answer;
            try { answer = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stalled.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException(Say.In("o site não respondeu", "the site did not answer", "el sitio no respondió")); }
            using var response = answer;
            response.EnsureSuccessStatusCode();
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                int read;
                while (true)
                {
                    stalled.CancelAfter(idle);
                    try { read = await input.ReadAsync(buffer, stalled.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new IOException(Say.In("o download parou de receber dados", "the download stopped receiving data", "la descarga dejó de recibir datos"));
                    }
                    if (read <= 0) break;
                    total += read;
                    // Mais do que o anunciado: para já, sem encher o disco.
                    if (total > size) throw new DownloadMismatchException(Say.In("o arquivo é maior do que o anunciado", "the file is larger than announced", "el archivo es más grande de lo anunciado"));
                    sha.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    progress?.Report((double)total / size);
                }
            }
            if (total != size) throw new DownloadMismatchException(Say.In("o arquivo chegou incompleto", "the file arrived incomplete", "el archivo llegó incompleto"));
            if (!string.Equals(Convert.ToHexStringLower(sha.GetHashAndReset()), sha256, StringComparison.Ordinal))
                throw new DownloadMismatchException(Say.In("a soma do arquivo baixado não confere com a publicada", "the checksum of the downloaded file does not match the published one", "la suma de verificación del archivo descargado no coincide con la publicada"));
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
}
