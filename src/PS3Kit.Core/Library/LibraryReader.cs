using System.Text.RegularExpressions;
using PS3Kit.Core.Items;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Library;

public enum LibraryKind { Game, Ps3Iso, Ps1Iso, Ps2Iso, PspIso, DvdIso, BluRayIso, Package, Theme, GameFolder, Rom }

/// <summary>Uma coisa que está no PS3: um jogo instalado (pasta), uma imagem de disco (um arquivo ou várias partes), um pacote, um tema.</summary>
/// <param name="Name">Nome mostrado: o do arquivo sem as partes, ou o identificador da pasta do jogo.</param>
/// <param name="Paths">Os arquivos (ou a pasta) que formam o item.</param>
/// <param name="Extras">Arquivos que acompanham o item (a capa de mesmo nome).</param>
public sealed record LibraryItem(LibraryKind Kind, string Name, IReadOnlyList<string> Paths, long? SizeBytes, DateTime? Modified,
    bool IsFolder = false, IReadOnlyList<string>? Extras = null)
{
    public IReadOnlyList<string> Extras { get; } = Extras ?? [];
}

/// <summary>Lê o que está no console, pasta por pasta, com a mesma listagem que a fila usa. Só lê.</summary>
public static class LibraryReader
{
    public const string GameRoot = "/dev_hdd0/game/";

    /// <summary>As pastas de conteúdo, na ordem em que a tela mostra.</summary>
    public static readonly IReadOnlyList<(LibraryKind Kind, string Dir)> Folders =
    [
        (LibraryKind.Game, GameRoot),
        (LibraryKind.GameFolder, ItemClassifier.GamesDir),
        (LibraryKind.Ps3Iso, ItemClassifier.IsoDir),
        (LibraryKind.Ps2Iso, ItemClassifier.Ps2Dir),
        (LibraryKind.Ps1Iso, ItemClassifier.Ps1Dir),
        (LibraryKind.PspIso, ItemClassifier.PspDir),
        (LibraryKind.DvdIso, ItemClassifier.DvdDir),
        (LibraryKind.BluRayIso, ItemClassifier.BluRayDir),
        (LibraryKind.Rom, RomFolders.RomsDir),
        (LibraryKind.Package, ItemClassifier.PackageDir),
        (LibraryKind.Theme, ItemClassifier.ThemeDir),
    ];

    private static readonly Regex GameIdRx = new("^[A-Z0-9]{9}$", RegexOptions.Compiled);
    private static readonly Regex SplitRx = new(@"^(?<base>.+\.iso)\.\d+$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] CoverExtensions = [".jpg", ".jpeg", ".png"];

    /// <summary>
    /// Pasta que não existe (o webMAN responde com um código de erro) conta como vazia. Console que não responde lança
    /// <see cref="WebManUnreachableException"/>: quem chama mostra o aviso e fica com o que já tinha.
    /// </summary>
    public static async Task<IReadOnlyList<LibraryItem>> ReadAsync(IWebMan web, CancellationToken ct)
    {
        var items = new List<LibraryItem>();
        foreach (var (kind, dir) in Folders)
        {
            IReadOnlyList<RemoteEntry> entries;
            try { entries = await web.ListAsync(dir.TrimEnd('/'), ct); }
            catch (WebManUnreachableException e) when (e.StatusCode is not null) { continue; }
            if (kind == LibraryKind.Rom)
            {
                await AddRomsAsync(web, entries, items, ct);
                continue;
            }
            items.AddRange(kind switch
            {
                LibraryKind.Game => Games(entries),
                LibraryKind.GameFolder => GameFolders(entries),
                _ => Files(kind, dir, entries),
            });
        }
        return items;
    }

    /// <summary>ROMs: uma pasta por sistema, e só as que o webMAN também lê. O nome mostrado leva o sistema.</summary>
    private static async Task AddRomsAsync(IWebMan web, IReadOnlyList<RemoteEntry> systems, List<LibraryItem> items, CancellationToken ct)
    {
        foreach (var system in systems.Where(s => s.IsFolder && RomFolders.IsRomFile(RomFolders.RomsDir + s.Name + "/x")).OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            IReadOnlyList<RemoteEntry> roms;
            try { roms = await web.ListAsync(RomFolders.RomsDir + system.Name, ct); }
            catch (WebManUnreachableException e) when (e.StatusCode is not null) { continue; }
            items.AddRange(Files(LibraryKind.Rom, RomFolders.RomsDir + system.Name + "/", roms).Select(i => i with { Name = $"{i.Name} ({system.Name})" }));
        }
    }

    private static IEnumerable<LibraryItem> Games(IReadOnlyList<RemoteEntry> entries) =>
        entries.Where(e => e.IsFolder && GameIdRx.IsMatch(e.Name))
            .OrderBy(e => e.Name, StringComparer.Ordinal)
            .Select(e => new LibraryItem(LibraryKind.Game, e.Name, [GameRoot + e.Name], null, e.Modified, IsFolder: true));

    /// <summary>Jogos de PS3 em pasta (como a fila envia): cada subpasta de GAMES é um item, com o nome que a pasta tem.</summary>
    private static IEnumerable<LibraryItem> GameFolders(IReadOnlyList<RemoteEntry> entries) =>
        entries.Where(e => e.IsFolder && e.Name is not ("." or ".."))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(e => new LibraryItem(LibraryKind.GameFolder, e.Name, [ItemClassifier.GamesDir + e.Name], null, e.Modified, IsFolder: true));

    // O nome da pasta vem do console e é livre: cada pedaço vai escapado, para "?" (que nessa página ALTERA o arquivo),
    // "#", "%" e espaço nunca chegarem crus ao endereço.
    private static string? FolderUrl(string folder) =>
        folder.Length == 0 || folder.Contains('/') || folder.Contains('\\') || folder is "." or ".." ? null
            : ItemClassifier.GamesDir + Uri.EscapeDataString(folder);

    /// <summary>Nome do jogo em pasta, lido do PARAM.SFO dele; null se não der.</summary>
    public static async Task<string?> FolderGameTitleAsync(IWebMan web, string folder, CancellationToken ct)
    {
        if (FolderUrl(folder) is not { } url) return null;
        try
        {
            var fields = PageParser.Sfo(await web.GetAsync($"/view.ps3{url}/PS3_GAME/PARAM.SFO", ct));
            return fields.TryGetValue("TITLE", out var title) && title.Length > 0 ? title
                : await TitleFromFileAsync(web, Uri.UnescapeDataString(url) + "/PS3_GAME/PARAM.SFO", ct);
        }
        catch (WebManUnreachableException) { return null; }
    }

    /// <summary>Tamanho da pasta do jogo, somado pelo console; null se não der.</summary>
    public static async Task<long?> FolderGameSizeAsync(IWebMan web, string folder, CancellationToken ct)
    {
        if (FolderUrl(folder) is not { } url) return null;
        try { return PageParser.StatBytes(await web.GetAsync($"/stat.ps3{url}", ct)); }
        catch (WebManUnreachableException) { return null; }
    }

    private static IEnumerable<LibraryItem> Files(LibraryKind kind, string dir, IReadOnlyList<RemoteEntry> entries)
    {
        var files = entries.Where(e => !e.IsFolder).ToList();
        var covers = files.Where(f => CoverExtensions.Contains(Path.GetExtension(f.Name).ToLowerInvariant())).ToList();
        // Partes de uma imagem dividida (.iso.0, .iso.1…) são um item só.
        // Um jogo de PS1 em .cue + .bin também: o .cue cita o .bin pelo nome, então mexer num só quebraria o jogo.
        var cues = files.Where(f => Path.GetExtension(f.Name).Equals(".cue", StringComparison.OrdinalIgnoreCase))
            .GroupBy(f => Path.GetFileNameWithoutExtension(f.Name), StringComparer.OrdinalIgnoreCase)   // o PS3 aceita "a.cue" e "A.cue" juntos
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        string Key(string name) =>
            SplitRx.Match(name) is { Success: true } m ? m.Groups["base"].Value
            : Path.GetExtension(name).Equals(".bin", StringComparison.OrdinalIgnoreCase) && cues.TryGetValue(Path.GetFileNameWithoutExtension(name), out var cue) ? cue
            : name;
        var groups = files.Except(covers).GroupBy(f => Key(f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups.OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (cues.Values.Contains(g.Key, StringComparer.OrdinalIgnoreCase) && g.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != g.Count())
                continue;   // dois .cue que só diferem em maiúsculas: não há como saber de qual é o .bin
            var parts = g.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var stem = Stem(g.Key);
            yield return new LibraryItem(kind, g.Key, parts.Select(f => dir + f.Name).ToList(),
                parts.All(f => f.SizeBytes is not null) ? parts.Sum(f => f.SizeBytes!.Value) : null,
                parts.Max(f => f.Modified),
                Extras: covers.Where(c => string.Equals(Path.GetFileNameWithoutExtension(c.Name), stem, StringComparison.OrdinalIgnoreCase)).Select(c => dir + c.Name).ToList());
        }
    }

    private static string Stem(string name) =>
        name.EndsWith(".bin.enc", StringComparison.OrdinalIgnoreCase) ? name[..^".bin.enc".Length] : Path.GetFileNameWithoutExtension(name);

    /// <summary>O nome do jogo instalado, lido do PARAM.SFO pela página do webMAN. Null se não há ou não responde.</summary>
    public static async Task<string?> GameTitleAsync(IWebMan web, string gameId, CancellationToken ct)
    {
        if (!GameIdRx.IsMatch(gameId)) return null;   // nada além do identificador entra no endereço
        try
        {
            // Sem "?" no endereço, nunca: nessa página "?CAMPO=valor" altera o arquivo.
            var fields = PageParser.Sfo(await web.GetAsync($"/view.ps3{GameRoot}{gameId}/PARAM.SFO", ct));
            return fields.TryGetValue("TITLE", out var title) && title.Length > 0 ? title
                : await TitleFromFileAsync(web, $"{GameRoot}{gameId}/PARAM.SFO", ct);
        }
        catch (WebManUnreachableException) { return null; }
    }

    /// <summary>
    /// A página do webMAN corta a ficha quando um campo é comprido (visto no console: a ficha com o texto de licença
    /// para antes de chegar ao nome). Aí o nome vem do próprio arquivo.
    /// </summary>
    private static async Task<string?> TitleFromFileAsync(IWebMan web, string sfoPath, CancellationToken ct)
    {
        if (await web.ReadFileAsync(sfoPath, ct) is not { } bytes || Tools.SfoFile.Parse(bytes) is not { } fields) return null;
        var title = fields.FirstOrDefault(f => f.Key == "TITLE").Value?.Trim();
        return string.IsNullOrEmpty(title) ? null : title;
    }

    /// <summary>O tamanho da pasta de um jogo instalado, somado pelo próprio console. Null se não responde.</summary>
    public static async Task<long?> GameSizeAsync(IWebMan web, string gameId, CancellationToken ct)
    {
        if (!GameIdRx.IsMatch(gameId)) return null;
        try { return PageParser.StatBytes(await web.GetAsync($"/stat.ps3{GameRoot}{gameId}", ct)); }
        catch (WebManUnreachableException) { return null; }
    }

    /// <summary>
    /// Um arquivo que esta tela pode apagar: dentro de uma das pastas de conteúdo (nunca a de jogos instalados), direto nela,
    /// sem subir de pasta. É a segunda trava; a primeira é o registro do que o programa enviou.
    /// </summary>
    public static bool IsRemovableFile(string path)
    {
        if (path.Contains("..", StringComparison.Ordinal) || path.Contains('\\') || path.EndsWith('/')) return false;
        foreach (var (kind, dir) in Folders)
        {
            if (kind == LibraryKind.Rom)
            {
                if (RomFolders.IsRomFile(path)) return true;
                continue;
            }
            if (kind is LibraryKind.Game or LibraryKind.GameFolder || !path.StartsWith(dir, StringComparison.Ordinal)) continue;
            var name = path[dir.Length..];
            return name.Length > 0 && !name.Contains('/');
        }
        return false;
    }
}
