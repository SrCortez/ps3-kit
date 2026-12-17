using System.Text.RegularExpressions;

namespace PS3Kit.Core.Items;

// Novos valores só no fim: o diário da fila guarda o número.
public enum ItemKind { Package, Theme, Ps3Iso, Ps1Iso, Ps2Iso, PspIso, DvdIso, BluRayIso, GameFolder }

public sealed record QueueItem(string LocalPath, ItemKind Kind, string GameKey, string Title, int Part, long SizeBytes, string RemoteDir);

/// <param name="Warnings">Avisos que não impedem o envio (PS1 sem .cue, PS2 em ISO comum).</param>
/// <param name="Unknown">Imagens de disco cujo console não deu para afirmar: quem chama pergunta e usa <see cref="ItemClassifier.As"/>.</param>
public sealed record ClassifyResult(IReadOnlyList<QueueItem> Items, IReadOnlyList<(string Path, string Reason)> Rejected,
    IReadOnlyList<(string Path, string Text)>? Warnings = null, IReadOnlyList<string>? Unknown = null,
    IReadOnlyList<(string Cover, string Disc)>? PendingCovers = null)
{
    /// <summary>Capas cuja imagem de disco está em <see cref="Unknown"/>: entram com ela (<see cref="ItemClassifier.CoverFor"/>) se a pessoa disser o que ela é.</summary>
    public IReadOnlyList<(string Cover, string Disc)> PendingCovers { get; } = PendingCovers ?? [];
    public IReadOnlyList<(string Path, string Text)> Warnings { get; } = Warnings ?? [];
    public IReadOnlyList<string> Unknown { get; } = Unknown ?? [];
}

public static class ItemClassifier
{
    public const string PackageDir = "/dev_hdd0/packages/";
    public const string ThemeDir = "/dev_hdd0/theme/";
    public const string IsoDir = "/dev_hdd0/PS3ISO/";
    public const string Ps1Dir = "/dev_hdd0/PSXISO/";
    public const string Ps2Dir = "/dev_hdd0/PS2ISO/";
    public const string PspDir = "/dev_hdd0/PSPISO/";
    public const string DvdDir = "/dev_hdd0/DVDISO/";
    public const string BluRayDir = "/dev_hdd0/BDISO/";
    /// <summary>Onde o webMAN procura jogos de PS3 em pasta.</summary>
    public const string GamesDir = "/dev_hdd0/GAMES/";
    public const int MaxFilesFromFolder = 2000;
    private const int MaxFolderDepth = 6;

    public static string Ps1NoCue => Say.In("Jogo de PS1 sem o arquivo .cue: alguns jogos (os que têm música em faixas de áudio) não abrem ou ficam sem som sem ele. Se você tem o .cue, adicione junto.", "PS1 game without its .cue file: some games (those with music in audio tracks) do not open, or have no sound, without it. If you have the .cue, add it too.");
    public static string Ps2PlainIso => Say.In("ISO comum de PS2: em PS3 com HEN o webMAN só abre PS2 no formato já encriptado (.BIN.ENC). Em console com CFW funciona. O programa envia assim mesmo, sem converter.", "Plain PS2 ISO: on a PS3 with HEN, webMAN only opens PS2 games already in the encrypted format (.BIN.ENC). On a console with CFW it works. The program sends it anyway, without converting.");

    private static readonly Regex CueFile = new(@"^\s*FILE\s+""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly string[] CoverExtensions = [".jpg", ".jpeg", ".png"];

    /// <summary>A pasta do webMAN para cada tipo de imagem de disco.</summary>
    public static string DirFor(ItemKind kind) => kind switch
    {
        ItemKind.Ps1Iso => Ps1Dir,
        ItemKind.Ps2Iso => Ps2Dir,
        ItemKind.PspIso => PspDir,
        ItemKind.DvdIso => DvdDir,
        ItemKind.BluRayIso => BluRayDir,
        ItemKind.Ps3Iso => IsoDir,
        ItemKind.Theme => ThemeDir,
        ItemKind.GameFolder => GamesDir,
        _ => PackageDir,
    };

    /// <summary>O item de uma imagem de disco cujo tipo a pessoa escolheu.</summary>
    public static QueueItem As(string path, ItemKind kind) => Plain(new FileInfo(path), kind, DirFor(kind));

    /// <summary>A capa como parte 2 do item de uma imagem de disco: vai para a mesma pasta, com o mesmo nome.</summary>
    public static QueueItem CoverFor(QueueItem disc, string coverPath) =>
        disc with { LocalPath = coverPath, SizeBytes = new FileInfo(coverPath).Length, Part = disc.Part + 1 };

    private static readonly Regex LeadingPart = new(@"^\s*(\d+)\s*-\s*", RegexOptions.Compiled);
    private static readonly Regex WordPart = new(@"\s*Parte\s*(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SplitIso = new(@"^(?<base>.+)\.iso\.(?<n>\d+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Classifica os arquivos; Items vem ordenado por GameKey e Part.</summary>
    public static ClassifyResult Build(IEnumerable<string> paths)
    {
        var items = new List<QueueItem>();
        var rejected = new List<(string, string)>();
        var warnings = new List<(string, string)>();
        var unknown = new List<string>();
        var pendingCovers = new List<(string, string)>();
        var all = new List<string>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(path)) AddFolder(path, 0, all, items, rejected);
            else all.Add(path);
        }
        all = all.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Arquivos .bin citados por um .cue da mesma leva: entram pelo .cue, não sozinhos.
        var cueBins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var covers = new List<FileInfo>();

        foreach (var path in all.Where(p => p.EndsWith(".cue", StringComparison.OrdinalIgnoreCase)))
            AddCue(path, items, rejected, cueBins);

        foreach (var path in all)
        {
            if (path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) || cueBins.Contains(Path.GetFullPath(path))) continue;
            var fi = new FileInfo(path);
            if (!fi.Exists) { rejected.Add((path, Say.In("Arquivo não encontrado.", "File not found."))); continue; }

            var name = fi.Name;
            var split = SplitIso.Match(name);
            if (split.Success)
            {
                var title = split.Groups["base"].Value;
                // Partes de ISO dividida: o índice na extensão manda; Part = índice + 1.
                if (!int.TryParse(split.Groups["n"].Value, out var idx) || idx == int.MaxValue)
                {
                    rejected.Add((path, Say.In("Índice da parte da ISO dividida é grande demais.", "The part number of the split ISO is too large.")));
                    continue;
                }
                var part = idx + 1;
                items.Add(new QueueItem(path, ItemKind.Ps3Iso, title, title, part, fi.Length, IsoDir));
                continue;
            }

            if (name.EndsWith(".bin.enc", StringComparison.OrdinalIgnoreCase))
            {
                var stem = name[..^".bin.enc".Length];
                items.Add(new QueueItem(fi.FullName, ItemKind.Ps2Iso, stem, stem, 1, fi.Length, Ps2Dir));
                continue;
            }

            switch (fi.Extension.ToLowerInvariant())
            {
                case ".iso":
                    switch (IsoSniffer.Detect(fi.FullName))
                    {
                        case DiscSystem.Ps3: items.Add(Plain(fi, ItemKind.Ps3Iso, IsoDir)); break;
                        case DiscSystem.Psp: items.Add(Plain(fi, ItemKind.PspIso, PspDir)); break;
                        case DiscSystem.Ps1: items.Add(Plain(fi, ItemKind.Ps1Iso, Ps1Dir)); break;
                        case DiscSystem.Ps2:
                            items.Add(Plain(fi, ItemKind.Ps2Iso, Ps2Dir));
                            warnings.Add((path, Ps2PlainIso));
                            break;
                        default: unknown.Add(path); break;
                    }
                    break;
                case ".bin":
                    // Sem .cue na leva: só entra se o conteúdo disser que é PS1, e com aviso.
                    if (IsoSniffer.Detect(fi.FullName) == DiscSystem.Ps1)
                    {
                        items.Add(Plain(fi, ItemKind.Ps1Iso, Ps1Dir));
                        warnings.Add((path, Ps1NoCue));
                    }
                    else
                    {
                        rejected.Add((path, Say.In("Arquivo .bin que não foi reconhecido como jogo de PS1. Se for de PS1, adicione o .cue que vem com ele; PS2 só no formato .BIN.ENC ou em .iso.", ".bin file not recognised as a PS1 game. If it is one, add the .cue that comes with it; PS2 only as .BIN.ENC or .iso.")));
                    }
                    break;
                case ".jpg" or ".jpeg" or ".png":
                    covers.Add(fi);
                    break;
                case ".p3t":
                    items.Add(Plain(fi, ItemKind.Theme, ThemeDir));
                    break;
                case ".pkg":
                    items.Add(Package(fi));
                    break;
                case ".zip" or ".rar" or ".7z":
                    rejected.Add((path, Say.In("Arquivo compactado: o programa não abre. Extraia no computador (botão direito no arquivo, Extrair tudo) e arraste a pasta que sair; o programa acha os arquivos dentro dela.", "Compressed file: the program does not open it. Extract it on the computer (right-click the file, Extract All) and drag the resulting folder; the program finds the files inside it.")));
                    break;
                default:
                    rejected.Add((path, Say.In($"Tipo de arquivo não suportado ({(fi.Extension.Length == 0 ? "sem extensão" : fi.Extension)}). Use .pkg, .p3t ou imagem de disco (.iso; PS1 em .cue com .bin; PS2 em .BIN.ENC).", $"Unsupported file type ({(fi.Extension.Length == 0 ? "no extension" : fi.Extension)}). Use .pkg, .p3t or a disc image (.iso; PS1 as .cue with .bin; PS2 as .BIN.ENC).")));
                    break;
            }
        }

        // A capa que está ao lado da imagem vai junto mesmo sem ter sido escolhida.
        var discs = items.Where(i => i.Kind is not (ItemKind.Package or ItemKind.Theme or ItemKind.GameFolder) && i.Part == 1)
            .Select(i => i.LocalPath).Concat(unknown);
        foreach (var disc in discs.ToList())
        {
            var stem = DiscStem(disc);
            if (covers.Any(c => string.Equals(Path.GetFileNameWithoutExtension(c.Name), stem, StringComparison.OrdinalIgnoreCase))) continue;
            var beside = CoverExtensions.Select(e => new FileInfo(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(disc))!, stem + e)))
                .FirstOrDefault(f => f.Exists);
            if (beside is not null) covers.Add(beside);
        }

        // Capa: imagem com o mesmo nome de uma imagem de disco da leva vai junto, para a mesma pasta.
        foreach (var cover in covers)
        {
            var stem = Path.GetFileNameWithoutExtension(cover.Name);
            var disc = items.FirstOrDefault(i => i.Kind is not (ItemKind.Package or ItemKind.Theme) && i.Part == 1
                && string.Equals(DiscStem(i.LocalPath), stem, StringComparison.OrdinalIgnoreCase));
            var asked = unknown.FirstOrDefault(u => string.Equals(DiscStem(u), stem, StringComparison.OrdinalIgnoreCase));
            if (disc is null && asked is not null)
                pendingCovers.Add((cover.FullName, asked));   // a imagem ainda espera a pessoa dizer o que é
            else if (disc is null)
                rejected.Add((cover.FullName, Say.In("Imagem sem jogo correspondente. Para enviar uma capa, adicione-a junto com a imagem de disco de mesmo nome (ex.: Jogo.iso e Jogo.jpg).", "Picture with no matching game. To send a cover, add it together with the disc image of the same name (for example Game.iso and Game.jpg).")));
            else
                items.Add(disc with { LocalPath = cover.FullName, SizeBytes = cover.Length, Part = 1 + items.Count(i => i.GameKey == disc.GameKey && i.Kind == disc.Kind) });
        }

        var ordered = items
            .OrderBy(i => i.GameKey, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Part)
            .ThenBy(i => i.LocalPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ClassifyResult(ordered, rejected, warnings, unknown, pendingCovers);
    }

    /// <summary>
    /// Uma pasta: se é um jogo de PS3 em pasta (tem <c>PS3_GAME/PARAM.SFO</c>), vira um item só; senão, os arquivos de
    /// dentro dela entram como se tivessem sido adicionados um a um.
    /// </summary>
    private static void AddFolder(string dir, int depth, List<string> all, List<QueueItem> items, List<(string, string)> rejected)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            // O limite já estourou numa pasta irmã: o aviso já foi dado uma vez, e ler o resto só travaria a tela.
            if (depth > 0 && all.Count >= MaxFilesFromFolder) return;
            if (File.Exists(Path.Combine(dir, "PS3_GAME", "PARAM.SFO")))
            {
                if (Transfer.FolderSender.HasLinks(info.FullName))
                {
                    rejected.Add((dir, Say.In("A pasta do jogo tem atalhos para outras pastas ou arquivos que estão só na nuvem. Esses pedaços não seriam enviados e o jogo chegaria incompleto. Deixe a pasta inteira no disco deste computador e adicione de novo.", "The game folder has shortcuts to other folders, or files that are only in the cloud. Those pieces would not be sent and the game would arrive incomplete. Keep the whole folder on this computer's disk and add it again.")));
                    return;
                }
                var name = info.Name;
                if (name.Any(c => c > 126 || c < 32) || name.Length > 100)
                {
                    rejected.Add((dir, Say.In("Jogo em pasta com nome que o PS3 pode não aceitar (acentos, símbolos ou nome longo demais). Renomeie a pasta usando só letras sem acento, números e espaços.", "Game folder with a name the PS3 may not accept (accents, symbols or too long). Rename the folder using only unaccented letters, numbers and spaces.")));
                    return;
                }
                var size = Transfer.FolderSender.Files(info.FullName).Sum(f => f.Size);
                items.Add(new QueueItem(info.FullName, ItemKind.GameFolder, name, name, 1, size, GamesDir));
                return;
            }
            if (depth >= MaxFolderDepth) { rejected.Add((dir, Say.In("Pasta dentro de pasta além do que o programa abre. Adicione-a direto.", "Folders nested deeper than the program opens. Add this one directly."))); return; }
            var files = info.GetFiles();
            var dirs = info.GetDirectories();
            if (depth == 0 && files.Length == 0 && dirs.Length == 0) { rejected.Add((dir, Say.In("Pasta vazia.", "Empty folder."))); return; }
            foreach (var f in files)
            {
                if (all.Count >= MaxFilesFromFolder) { rejected.Add((dir, Say.In($"A pasta tem mais de {MaxFilesFromFolder} arquivos; os demais ficaram de fora. Adicione em levas menores.", $"The folder has more than {MaxFilesFromFolder} files; the rest were left out. Add them in smaller batches."))); return; }
                all.Add(f.FullName);
            }
            foreach (var d in dirs) AddFolder(d.FullName, depth + 1, all, items, rejected);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            rejected.Add((dir, Say.In("Não foi possível ler a pasta: ", "Could not read the folder: ") + e.Message));
        }
    }

    /// <summary>O nome de uma imagem de disco sem as extensões (.iso, .cue, .bin, .BIN.ENC, .iso.0).</summary>
    private static string DiscStem(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".bin.enc", StringComparison.OrdinalIgnoreCase)) return name[..^".bin.enc".Length];
        var split = SplitIso.Match(name);
        return split.Success ? split.Groups["base"].Value : Path.GetFileNameWithoutExtension(name);
    }

    /// <summary>Jogo de PS1: o .cue e cada .bin que ele cita viram um item só, em partes. Um .bin citado que falta recusa o jogo inteiro.</summary>
    private static void AddCue(string cuePath, List<QueueItem> items, List<(string, string)> rejected, HashSet<string> cueBins)
    {
        var cue = new FileInfo(cuePath);
        if (!cue.Exists) { rejected.Add((cuePath, Say.In("Arquivo não encontrado.", "File not found."))); return; }
        string text;
        try
        {
            if (cue.Length > 1024 * 1024) { rejected.Add((cuePath, Say.In("Arquivo .cue grande demais para ser uma lista de faixas.", ".cue file too large to be a list of tracks."))); return; }
            text = File.ReadAllText(cue.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            rejected.Add((cuePath, Say.In("Não foi possível ler o arquivo .cue.", "Could not read the .cue file.")));
            return;
        }

        var folder = cue.DirectoryName!;
        // Só o nome do arquivo conta: um .cue não pode apontar para fora da própria pasta.
        var bins = CueFile.Matches(text).Select(m => Path.Combine(folder, Path.GetFileName(m.Groups[1].Value))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (bins.Count == 0) { rejected.Add((cuePath, Say.In("O arquivo .cue não cita nenhum arquivo de jogo.", "The .cue file names no game file."))); return; }
        var missing = bins.FirstOrDefault(b => !File.Exists(b));
        if (missing is not null)
        {
            rejected.Add((cuePath, Say.In($"O .cue cita \"{Path.GetFileName(missing)}\", que não está na mesma pasta. O jogo não foi adicionado.", $"The .cue names \"{Path.GetFileName(missing)}\", which is not in the same folder. The game was not added.")));
            return;
        }

        var title = Path.GetFileNameWithoutExtension(cue.Name);
        items.Add(new QueueItem(cue.FullName, ItemKind.Ps1Iso, title, title, 1, cue.Length, Ps1Dir));
        for (var i = 0; i < bins.Count; i++)
        {
            cueBins.Add(Path.GetFullPath(bins[i]));
            items.Add(new QueueItem(bins[i], ItemKind.Ps1Iso, title, title, i + 2, new FileInfo(bins[i]).Length, Ps1Dir));
        }
    }

    private static QueueItem Plain(FileInfo fi, ItemKind kind, string dir)
    {
        var (part, baseName, _) = ParseName(Path.GetFileNameWithoutExtension(fi.Name));
        return new QueueItem(fi.FullName, kind, baseName, baseName, part, fi.Length, dir);
    }

    private static QueueItem Package(FileInfo fi)
    {
        var (part, baseName, numbered) = ParseName(Path.GetFileNameWithoutExtension(fi.Name));
        var info = PkgHeader.Read(fi.FullName);
        // Arquivo numerado ("2 - X", "X Parte 2"): o nome agrupa. As partes de um jogo real trazem ContentIds
        // diferentes (dados, correção, licença), então o ContentId só serve de chave para arquivo sem número.
        var key = numbered ? baseName : info?.ContentId ?? baseName;
        return new QueueItem(fi.FullName, ItemKind.Package, key, info?.Title ?? baseName, part, fi.Length, PackageDir);
    }

    /// <summary>Extrai o número da parte ("2 - X" ou "X Parte 2") e devolve o nome sem o marcador; sem marcador, parte 1.</summary>
    private static (int Part, string BaseName, bool Numbered) ParseName(string stem)
    {
        var m = LeadingPart.Match(stem);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var lead)) return (lead, stem[m.Length..].Trim(), true);
        m = WordPart.Match(stem);
        if (m.Success && int.TryParse(m.Groups[1].Value, out var word)) return (word, WordPart.Replace(stem, "", 1).Trim(), true);
        return (1, stem.Trim(), false);
    }
}
