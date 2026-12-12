using System.Security.Cryptography;
using System.Text.RegularExpressions;
using PS3Kit.Core.Items;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tools;

public enum CompareOutcome
{
    /// <summary>Mesmo tamanho e mesma soma: a cópia do console é igual à do computador.</summary>
    Same,
    /// <summary>Mesmo tamanho, soma diferente: a cópia do console está corrompida (ou é outro arquivo).</summary>
    DifferentContent,
    DifferentSize,
    /// <summary>Não há arquivo com este nome na pasta para onde a fila o mandaria.</summary>
    NotOnConsole,
    /// <summary>Tamanho igual, mas grande demais para pedir a soma ao console sem medir quanto ele demora.</summary>
    SameSizeOnly,
    /// <summary>O programa não sabe para que pasta este arquivo iria.</summary>
    NotSendable,
    /// <summary>O console não devolveu a soma.</summary>
    NoAnswer,
}

public sealed record CompareResult(CompareOutcome Outcome, string? RemotePath = null, long? RemoteSize = null, string? LocalMd5 = null, string? RemoteMd5 = null);

/// <summary>Confere se a cópia que está no console é igual ao arquivo do computador. Só lê, dos dois lados.</summary>
public static class Md5Check
{
    /// <summary>
    /// Acima disso só o tamanho é comparado. Medido no console (webMAN 1.47.50e): 1 GB em 43 s e 4,3 GB em 3 min 13 s,
    /// cerca de 22 MB/s e sempre com a soma certa. O teto fica na faixa medida.
    /// </summary>
    public const long MaxBytesForConsoleSum = 5L << 30;

    /// <summary>Quanto esperar pela soma do console: metade da velocidade medida, mais uma folga.</summary>
    public static TimeSpan ConsoleSumTimeout(long sizeBytes) =>
        TimeSpan.FromSeconds(60 + sizeBytes / (double)(10L << 20));

    private static readonly string[] ImageDirs =
        [ItemClassifier.IsoDir, ItemClassifier.Ps2Dir, ItemClassifier.Ps1Dir, ItemClassifier.PspDir, ItemClassifier.DvdDir, ItemClassifier.BluRayDir];

    private static readonly Regex Md5Rx = new(@"MD5:\s*(?:<[^>]*>\s*)*([0-9a-fA-F]{32})\b", RegexOptions.Compiled);

    /// <summary>A soma que a página <c>/md5.ps3</c> mostra; null se não mostra.</summary>
    public static string? ParseConsoleMd5(string html) =>
        Md5Rx.Match(html) is { Success: true } m ? m.Groups[1].Value.ToLowerInvariant() : null;

    public static async Task<string> LocalMd5Async(string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, useAsync: true);
        var buffer = new byte[1 << 20];
        long done = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            md5.AppendData(buffer, 0, read);
            done += read;
            if (stream.Length > 0) progress?.Report((double)done / stream.Length);
        }
        return Convert.ToHexStringLower(md5.GetHashAndReset());
    }

    public static async Task<CompareResult> CompareAsync(IWebMan web, string localPath, IProgress<double>? progress, CancellationToken ct)
    {
        var built = ItemClassifier.Build([localPath]);
        var name = Path.GetFileName(localPath);
        // Imagem de disco que o programa não sabe de que console é: pode estar em qualquer uma das pastas de imagem.
        IReadOnlyList<string> dirs = built.Items.Count == 1 ? [built.Items[0].RemoteDir]
            : built.Items.Count == 0 && built.Unknown.Count == 1 ? ImageDirs
            : [];
        if (dirs.Count == 0) return new CompareResult(CompareOutcome.NotSendable);

        string? path = null;
        foreach (var dir in dirs)
        {
            IReadOnlyList<RemoteEntry> entries;
            try { entries = await web.ListAsync(dir.TrimEnd('/'), ct); }
            catch (WebManUnreachableException e) when (e.StatusCode is not null) { continue; }
            if (entries.FirstOrDefault(e => !e.IsFolder && string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) is { } remote)
            {
                path = dir + remote.Name;
                break;
            }
        }
        if (path is null) return new CompareResult(CompareOutcome.NotOnConsole);

        var size = new FileInfo(localPath).Length;
        // O tamanho da listagem é arredondado; o exato vem da página de detalhes. Sem ele, só a soma decide.
        var exact = await PageParser.ExactSizeAsync(web, path, ct);
        if (exact is { } remoteSize && remoteSize != size) return new CompareResult(CompareOutcome.DifferentSize, path, remoteSize);
        if (size > MaxBytesForConsoleSum)
            return new CompareResult(exact is null ? CompareOutcome.NoAnswer : CompareOutcome.SameSizeOnly, path, exact);

        var local = await LocalMd5Async(localPath, progress, ct);
        string? console;
        try { console = ParseConsoleMd5(await web.GetSlowAsync("/md5.ps3" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString)), ConsoleSumTimeout(size), ct)); }
        catch (WebManUnreachableException) { console = null; }
        if (console is null) return new CompareResult(CompareOutcome.NoAnswer, path, exact, local);
        return new CompareResult(console == local ? CompareOutcome.Same : CompareOutcome.DifferentContent, path, exact, local, console);
    }
}
