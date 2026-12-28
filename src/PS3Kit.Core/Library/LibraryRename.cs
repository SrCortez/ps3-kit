using PS3Kit.Core.Items;

namespace PS3Kit.Core.Library;

/// <summary>O que a Biblioteca precisa do FTP para trocar um arquivo de nome ou de pasta.</summary>
public interface IRemoteRename : IAsyncDisposable
{
    Task<bool> ExistsAsync(string path);
    Task RenameAsync(string from, string to);
    Task EnsureDirAsync(string dir);
}

public enum RenameProblem { None, NotAFile, SeveralParts, BadName, SameName, WrongFolder }

/// <param name="Pairs">De → para; o primeiro é o item, os outros são a capa que o acompanha.</param>
public sealed record RenamePlan(RenameProblem Problem, IReadOnlyList<(string From, string To)> Pairs)
{
    public static RenamePlan Fail(RenameProblem p) => new(p, []);
}

public sealed class RenameConflictException(string path) : Exception(Say.In("Já existe no PS3: ", "Already on the PS3: ", "Ya existe en la PS3: ") + path)
{
    public string Path { get; } = path;
}

/// <summary>
/// Trocar o nome de um item, ou mudá-lo para a pasta de outro tipo de jogo. Só arquivo único direto numa pasta de conteúdo
/// (as mesmas travas da remoção); a extensão não muda; nada é gravado por cima do que já existe.
/// </summary>
public static class LibraryRename
{
    public const int MaxNameLength = 100;
    private static readonly char[] Forbidden = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>As pastas para onde um item pode mudar: só entre tipos de imagem de disco.</summary>
    public static IReadOnlyList<LibraryKind> MoveTargets(LibraryItem item) =>
        IsDisc(item.Kind) && Single(item) is not null
            ? LibraryReader.Folders.Select(f => f.Kind).Where(k => IsDisc(k) && k != item.Kind).ToList()
            : [];

    private static bool IsDisc(LibraryKind k) => k is not (LibraryKind.Game or LibraryKind.GameFolder or LibraryKind.Package or LibraryKind.Theme or LibraryKind.Rom);

    private static string? Single(LibraryItem item) =>
        !item.IsFolder && item.Paths.Count == 1 && LibraryReader.IsRemovableFile(item.Paths[0]) ? item.Paths[0] : null;

    /// <summary>O nome sem a extensão, para a pessoa editar.</summary>
    public static string Stem(LibraryItem item) => item.Paths.Count > 0 ? Split(FileName(item.Paths[0])).Stem : item.Name;

    public static RenamePlan Rename(LibraryItem item, string newStem)
    {
        if (item.IsFolder) return RenamePlan.Fail(RenameProblem.NotAFile);
        if (item.Paths.Count != 1) return RenamePlan.Fail(RenameProblem.SeveralParts);
        if (Single(item) is not { } from) return RenamePlan.Fail(RenameProblem.WrongFolder);
        newStem = newStem.Trim();
        if (!IsGoodStem(newStem)) return RenamePlan.Fail(RenameProblem.BadName);
        var (stem, ext) = Split(FileName(from));
        if (newStem == stem) return RenamePlan.Fail(RenameProblem.SameName);
        var dir = from[..(from.LastIndexOf('/') + 1)];
        return Plan(item, from, dir, dir, stem, newStem, ext);
    }

    public static RenamePlan Move(LibraryItem item, LibraryKind target)
    {
        if (item.IsFolder) return RenamePlan.Fail(RenameProblem.NotAFile);
        if (item.Paths.Count != 1) return RenamePlan.Fail(RenameProblem.SeveralParts);
        if (Single(item) is not { } from || !MoveTargets(item).Contains(target)) return RenamePlan.Fail(RenameProblem.WrongFolder);
        var (stem, ext) = Split(FileName(from));
        var dir = from[..(from.LastIndexOf('/') + 1)];
        return Plan(item, from, dir, LibraryReader.Folders.First(f => f.Kind == target).Dir, stem, stem, ext);
    }

    private static RenamePlan Plan(LibraryItem item, string from, string dir, string toDir, string stem, string newStem, string ext)
    {
        var pairs = new List<(string, string)> { (from, toDir + newStem + ext) };
        foreach (var extra in item.Extras.Where(LibraryReader.IsRemovableFile))
        {
            var name = FileName(extra);
            if (!extra.StartsWith(dir, StringComparison.Ordinal) || !name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)) continue;
            pairs.Add((extra, toDir + newStem + name[stem.Length..]));
        }
        return pairs.All(p => LibraryReader.IsRemovableFile(p.Item2)) ? new RenamePlan(RenameProblem.None, pairs) : RenamePlan.Fail(RenameProblem.BadName);
    }

    /// <summary>
    /// Confere que nenhum destino existe e só então troca. A capa vem depois do item: se ela falhar, o item já mudou e a
    /// capa fica com o nome antigo (devolve o que de fato mudou).
    /// </summary>
    public static async Task<IReadOnlyList<(string From, string To)>> ApplyAsync(IRemoteRename ftp, RenamePlan plan)
    {
        if (plan.Problem != RenameProblem.None || plan.Pairs.Count == 0) throw new InvalidOperationException("plano inválido");
        foreach (var (_, to) in plan.Pairs)
            if (await ftp.ExistsAsync(to)) throw new RenameConflictException(to);
        var done = new List<(string, string)>();
        var toDir = plan.Pairs[0].To[..(plan.Pairs[0].To.LastIndexOf('/') + 1)];
        await ftp.EnsureDirAsync(toDir);
        await ftp.RenameAsync(plan.Pairs[0].From, plan.Pairs[0].To);
        done.Add(plan.Pairs[0]);
        foreach (var pair in plan.Pairs.Skip(1))
        {
            try { await ftp.RenameAsync(pair.From, pair.To); done.Add(pair); }
            catch (IOException) { break; }
        }
        return done;
    }

    private static bool IsGoodStem(string s) =>
        s.Length is > 0 and <= MaxNameLength && !s.StartsWith('.') && !s.EndsWith('.') && !s.Contains("..", StringComparison.Ordinal)
        && s.IndexOfAny(Forbidden) < 0 && !s.Any(char.IsControl);

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>"Jogo.BIN.ENC" é nome + ".BIN.ENC"; o resto, nome + última extensão.</summary>
    private static (string Stem, string Ext) Split(string name)
    {
        if (name.EndsWith(".BIN.ENC", StringComparison.OrdinalIgnoreCase) && name.Length > 8) return (name[..^8], name[^8..]);
        // Imagem dividida com uma parte so no console: "Jogo.iso.0" e nome + ".iso.0", senao o ".iso" se perderia.
        if (System.Text.RegularExpressions.Regex.Match(name, @"^(.+)(\.iso\.\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m)
            return (m.Groups[1].Value, m.Groups[2].Value);
        var dot = name.LastIndexOf('.');
        return dot > 0 ? (name[..dot], name[dot..]) : (name, "");
    }
}
