using System.Security.Cryptography;
using System.Text;
using PS3Kit.Core.Transfer;

namespace PS3Kit.Core.Items;

/// <summary>
/// A identidade do arquivo do computador, para saber se o que está no PS3 com o mesmo nome veio dele: o tamanho e a soma de
/// três amostras (começo, meio e fim). Não usa a data: baixar ou copiar o mesmo arquivo de novo não o torna outro.
/// Numa pasta, a lista dos arquivos com os tamanhos e a amostra da ficha do jogo.
/// </summary>
public static class SourceStamp
{
    private const int Sample = 1 << 20;

    public static string Of(string localPath)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total;
        if (Directory.Exists(localPath))
        {
            var root = Path.GetFullPath(localPath);
            total = 0;
            foreach (var (full, relative, size) in LocalFile.Guard(root, () => FolderSender.Files(root)))
            {
                total += size;
                sha.AppendData(Encoding.UTF8.GetBytes($"{relative}|{size}\n"));
                if (string.Equals(relative, FolderSender.Marker, StringComparison.OrdinalIgnoreCase)) AppendSamples(sha, full);
            }
        }
        else total = AppendSamples(sha, localPath);
        return total + ":" + Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private static long AppendSamples(IncrementalHash sha, string path) => LocalFile.Guard(path, () =>
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var length = file.Length;
        var buffer = new byte[Sample];
        long read = 0;
        foreach (var at in new[] { 0, (length - Sample) / 2, length - Sample })
        {
            var from = Math.Max(at, read);   // arquivo pequeno: as amostras se encostam, nenhum trecho entra duas vezes
            if (from >= length) continue;
            file.Seek(from, SeekOrigin.Begin);
            var n = file.ReadAtLeast(buffer, Sample, throwOnEndOfStream: false);
            sha.AppendData(buffer, 0, n);
            read = from + n;
        }
        return length;
    });
}
