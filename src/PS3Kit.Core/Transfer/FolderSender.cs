namespace PS3Kit.Core.Transfer;

/// <summary>
/// Envia uma pasta inteira (um jogo em pasta) por FTP, arquivo por arquivo, para dentro de <c>remoteDir/nome-da-pasta/</c>.
/// Um caminho que não é pasta segue para o remetente de arquivos. Regras:
/// a pasta de destino que já existe e não é nossa nunca é mexida (vira "nome (2)"); a que é nossa é retomada — arquivo
/// completo é pulado, parcial continua de onde parou, desde que a pasta do computador ainda seja a mesma; a ficha do jogo (<c>PS3_GAME/PARAM.SFO</c>) vai primeiro, e é por ela
/// que se sabe que a pasta existe no console.
/// </summary>
public sealed class FolderSender(IFtpOps ops, Func<string, bool> isOurs, ISender files, TimeSpan[]? retryDelays = null,
    Func<string, string, bool>? cameFrom = null) : ISender
{
    public const string Marker = "PS3_GAME/PARAM.SFO";
    private const int MaxAttempts = 5;

    public async Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
    {
        if (!Directory.Exists(localPath)) return await files.SendAsync(localPath, remoteDir, p, ct, nameChosen);

        var root = Path.GetFullPath(localPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var list = LocalFile.Guard(root, () => Files(root));
        var total = list.Sum(f => f.Size);
        var name = await ChooseFolderAsync(root, remoteDir, ct);
        nameChosen?.Invoke(name);
        var target = FtpSender.Join(remoteDir, name) + "/";

        // Dentro da nossa pasta tudo é nosso: o arquivo que já está lá é o de uma tentativa anterior.
        var one = new FtpSender(ops, _ => true, retryDelays);
        long done = 0;
        foreach (var (full, relative, size) in list)
        {
            ct.ThrowIfCancellationRequested();
            var slash = relative.LastIndexOf('/');
            var dir = slash < 0 ? target : target + relative[..(slash + 1)];
            var before = done;
            // Conferido antes: o remetente de arquivos, diante de um arquivo maior que o local, escolheria outro nome.
            var remoteFile = dir + Path.GetFileName(full);
            if (await RetryAsync(() => ops.SizeAsync(remoteFile), ct) is { } there && there > size)
                throw new TransferIncompleteException(Say.In($"{remoteFile} no PS3 é maior que o arquivo local; a pasta do console não bate com a do computador.", $"{remoteFile} on the PS3 is larger than the local file; the folder on the console does not match the one on the computer.", $"{remoteFile} en la PS3 es más grande que el archivo del PC; la carpeta de la consola no coincide con la del PC."));
            var sentAs = await one.SendAsync(full, dir, new Inline(sp => p.Report(new SendProgress(before + sp.Sent, total, sp.BytesPerSecond))), ct);
            if (!string.Equals(sentAs, Path.GetFileName(full), StringComparison.Ordinal))
                throw new TransferIncompleteException(Say.In($"{dir}{Path.GetFileName(full)} no PS3 é maior que o arquivo local; a pasta do console não bate com a do computador.", $"{dir}{Path.GetFileName(full)} on the PS3 is larger than the local file; the folder on the console does not match the one on the computer.", $"{dir}{Path.GetFileName(full)} en la PS3 es más grande que el archivo del PC; la carpeta de la consola no coincide con la del PC."));
            done += size;
        }
        p.Report(new SendProgress(total, total, 0));
        return name;
    }

    /// <summary>Os arquivos da pasta, a ficha do jogo primeiro; caminho relativo com "/". Atalhos para outras pastas não são seguidos.</summary>
    public static IReadOnlyList<(string Full, string Relative, long Size)> Files(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        return new DirectoryInfo(root).EnumerateFiles("*", options)
            .Select(f => (f.FullName, Relative: Path.GetRelativePath(root, f.FullName).Replace('\\', '/'), f.Length))
            .OrderBy(f => string.Equals(f.Relative, Marker, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(f => f.Relative, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Se há, dentro da pasta, atalho para outra pasta (junção, link) ou arquivo que não está de fato no disco (só na
    /// nuvem). <see cref="Files"/> pula esses, então a pasta enviada ficaria incompleta sem ninguém saber.
    /// </summary>
    public static bool HasLinks(string root) =>
        new System.IO.Enumeration.FileSystemEnumerable<bool>(root, (ref System.IO.Enumeration.FileSystemEntry e) => true,
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
        {
            ShouldIncludePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => e.Attributes.HasFlag(FileAttributes.ReparsePoint),
            ShouldRecursePredicate = (ref System.IO.Enumeration.FileSystemEntry e) => !e.Attributes.HasFlag(FileAttributes.ReparsePoint),
        }.Any();

    private Task<string> ChooseFolderAsync(string root, string remoteDir, CancellationToken ct) => RetryAsync(async () =>
    {
        var folder = Path.GetFileName(root);
        for (var n = 1; ; n++)
        {
            var name = n == 1 ? folder : $"{folder} ({n})";
            var path = FtpSender.Join(remoteDir, name);
            var marker = path + "/" + Marker;
            // A pasta que já existe e não é nossa fica como está, tenha ou não a ficha do jogo: pode ser a cópia pela
            // metade de outro programa, e completar por cima dela estragaria os arquivos de lá.
            var there = await ops.DirExistsAsync(path) || await ops.SizeAsync(marker) is not null || await ops.ExistsAsync(marker);
            if (!there || (isOurs(path) && cameFrom?.Invoke(path, root) != false)) return name;
        }
    }, ct);

    /// <summary>A mesma paciência do envio de arquivos: a conexão que o PS3 encerrou volta na tentativa seguinte.</summary>
    private async Task<T> RetryAsync<T>(Func<Task<T>> op, CancellationToken ct)
    {
        var delays = retryDelays is { Length: > 0 } ? retryDelays : [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)];
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return await op(); }
            catch (IOException) when (attempt < MaxAttempts) { await Task.Delay(delays[Math.Min(attempt, delays.Length) - 1], ct); }
        }
    }

    private sealed class Inline(Action<SendProgress> report) : IProgress<SendProgress>
    {
        public void Report(SendProgress value) => report(value);
    }
}
