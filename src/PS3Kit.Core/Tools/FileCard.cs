using PS3Kit.Core.Items;

namespace PS3Kit.Core.Tools;

public enum FileKind { Unknown, Package, Ps3Disc, Ps2Disc, Ps1Disc, PspDisc, Theme, Sfo }

/// <summary>O que o programa conseguiu dizer de um arquivo, lendo só o começo dele.</summary>
/// <param name="Fields">Pares "campo, valor" com os nomes técnicos; a tela traduz os que conhece.</param>
/// <param name="Problem">Algo errado que a pessoa precisa saber (arquivo cortado, extensão que não bate com o conteúdo).</param>
public sealed record FileCard(string Path, FileKind Kind, long Size, DateTime Modified, IReadOnlyList<KeyValuePair<string, string>> Fields,
    FileProblem Problem = FileProblem.None, PkgInfo? Package = null);

public enum FileProblem { None, Truncated, ExtensionDoesNotMatch }

/// <summary>"O que é este arquivo?" Sempre pelo conteúdo; a extensão só serve para apontar quando ela não bate.</summary>
public static class FileCards
{
    public static FileCard Describe(string path)
    {
        var info = new FileInfo(path);
        var head = Head(path, 16);
        var ext = info.Extension.ToLowerInvariant();
        List<KeyValuePair<string, string>> fields = [];

        if (PkgHeader.Read(path) is { } pkg)
        {
            fields.Add(new("CONTENT_ID", pkg.ContentId));
            if (pkg.TitleId is { } id) fields.Add(new("TITLE_ID", id));
            fields.Add(new("FAMILY", pkg.Family.ToString()));
            if (pkg.DeclaredSize is { } declared) fields.Add(new("DECLARED_SIZE", declared.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return new FileCard(path, FileKind.Package, info.Length, info.LastWriteTime, fields,
                pkg.IsTruncated(info.Length) ? FileProblem.Truncated : ext == ".pkg" ? FileProblem.None : FileProblem.ExtensionDoesNotMatch, pkg);
        }

        if (SfoFile.LooksLikeSfo(head))
        {
            var sfo = SfoFile.Read(path);
            return new FileCard(path, FileKind.Sfo, info.Length, info.LastWriteTime, sfo ?? [], sfo is null ? FileProblem.Truncated : FileProblem.None);
        }

        if (head.Length >= 4 && head[0] == (byte)'P' && head[1] == (byte)'3' && head[2] == (byte)'T' && head[3] == (byte)'F')
            return new FileCard(path, FileKind.Theme, info.Length, info.LastWriteTime, fields, ext == ".p3t" ? FileProblem.None : FileProblem.ExtensionDoesNotMatch);

        var kind = IsoSniffer.Detect(path) switch
        {
            DiscSystem.Ps3 => FileKind.Ps3Disc,
            DiscSystem.Ps2 => FileKind.Ps2Disc,
            DiscSystem.Ps1 => FileKind.Ps1Disc,
            DiscSystem.Psp => FileKind.PspDisc,
            _ => FileKind.Unknown,
        };
        // Um arquivo com extensão conhecida cujo conteúdo não é o esperado: a pessoa precisa saber antes de enviar.
        var mismatch = kind == FileKind.Unknown && ext is ".pkg" or ".p3t" or ".sfo";
        return new FileCard(path, kind, info.Length, info.LastWriteTime, fields, mismatch ? FileProblem.ExtensionDoesNotMatch : FileProblem.None);
    }

    private static byte[] Head(string path, int count)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[count];
            var read = stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
            return buffer[..read];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
