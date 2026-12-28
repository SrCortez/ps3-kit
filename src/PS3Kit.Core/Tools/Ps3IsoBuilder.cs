using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PS3Kit.Core.Tools;

public enum IsoBuildProblem
{
    /// <summary>A pasta não tem <c>PS3_GAME/PARAM.SFO</c> com o identificador do jogo.</summary>
    NotAGameFolder,
    /// <summary>Um nome de arquivo ou pasta não cabe no formato.</summary>
    NameTooLong,
    /// <summary>Pastas demais para o formato.</summary>
    TooManyFolders,
    /// <summary>Um arquivo mudou de tamanho entre a leitura da pasta e a gravação.</summary>
    SourceChanged,
    /// <summary>Há um atalho para outro lugar, ou um arquivo que só está na nuvem: a imagem sairia sem ele.</summary>
    Link,
    /// <summary>Falta um pedaço de um arquivo partido em .66600, .66601…</summary>
    MissingPart,
}

public sealed class IsoBuildException(IsoBuildProblem problem, string detail) : Exception(detail)
{
    public IsoBuildProblem Problem { get; } = problem;
}

/// <summary>O que vai para a imagem, já com cada coisa no seu lugar. Sai de <see cref="Ps3IsoBuilder.Plan"/>.</summary>
public sealed class Ps3IsoLayout
{
    internal Ps3IsoLayout() { }

    public required string TitleId { get; init; }
    public required string Title { get; init; }
    /// <summary>Tamanho exato do arquivo .iso que será gravado.</summary>
    public long IsoBytes => (long)TotalSectors * Ps3IsoBuilder.Sector;
    public int FileCount { get; internal set; }
    public int FolderCount => Dirs.Count - 1;
    /// <summary>Arquivos de <c>PS3_UPDATE</c> (a atualização de sistema que vem no disco), que ficam de fora.</summary>
    public int SkippedUpdateFiles { get; internal set; }
    /// <summary>Nome sugerido para o arquivo: "Nome do jogo [BLES01234].iso".</summary>
    public string SuggestedFileName => Ps3IsoBuilder.FileNameFor(Title, TitleId);

    internal List<Ps3IsoBuilder.Dir> Dirs { get; } = [];
    internal uint FirstFileSector { get; set; }
    internal uint TotalSectors { get; set; }
    internal byte[] Head { get; set; } = [];
    internal uint MaxExtent { get; init; }
}

/// <summary>
/// Monta uma imagem de disco de PS3 (.iso) a partir de uma pasta de jogo (a que tem <c>PS3_GAME</c> dentro). O formato é o
/// mesmo que o <c>makeps3iso</c> de Estwald grava (github.com/bucanero/ps3iso-utils, GPL-3.0), lido no código dele: os dois
/// primeiros setores com a marca "PlayStation3" e o identificador do jogo, nomes em maiúsculas na árvore principal, nomes
/// como estão na árvore Joliet, arquivo acima de 4 GB em vários trechos, e a pasta <c>PS3_UPDATE</c> vazia.
/// Só lê a pasta; nada é decriptado nem alterado.
/// </summary>
public static partial class Ps3IsoBuilder
{
    public const int Sector = 2048;
    /// <summary>O maior trecho de um arquivo num registro de pasta: 4 GB menos um setor.</summary>
    public const uint StandardMaxExtent = 0xFFFFF800;
    public const int MaxFolders = 60_000;
    private const int MaxNameBytes = 213;   // nome + ";1" + registro tem de caber em 254 bytes
    private const int MaxNameChars = 105;   // o mesmo, na árvore de nomes em dois bytes por letra
    private const int PathTablesAt = 20;
    private const int FoldersAt = 32;

    internal sealed class Dir
    {
        public required string Name;
        public required string FullPath;
        public int Parent;                    // posição do pai na lista, contada a partir de 1 (a raiz aponta para si)
        public DateTime Modified;
        public List<Dir> Dirs = [];
        public List<Item> Files = [];
        public uint PrimarySectors, JolietSectors, PrimaryLba, JolietLba;
    }

    internal sealed class Item
    {
        public required string Name;
        public required List<string> Sources;   // mais de um quando o arquivo veio partido em .66600, .66601…
        public long Size;
        public DateTime Modified;
        public uint Lba;
    }

    [GeneratedRegex(@"\.666\d\d$")]
    private static partial Regex SplitPart();

    [GeneratedRegex(@"^[A-Z]{4}\d{5}$")]
    private static partial Regex TitleIdShape();

    public static string FileNameFor(string title, string titleId)
    {
        var clean = new string(title.Select(c => c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? ' ' : c).ToArray());
        clean = Regex.Replace(clean, @"\s+", " ").Trim(' ', '.');
        if (clean.Length > 80) clean = clean[..80].TrimEnd(' ', '.');
        return (clean.Length == 0 ? titleId : $"{clean} [{titleId}]") + ".iso";
    }

    /// <summary>Lê a pasta e decide o lugar de cada coisa. Não grava nada.</summary>
    public static Ps3IsoLayout Plan(string gameFolder, CancellationToken ct = default) => Plan(gameFolder, StandardMaxExtent, ct);

    internal static Ps3IsoLayout Plan(string gameFolder, uint maxExtent, CancellationToken ct = default)
    {
        if (maxExtent == 0 || maxExtent % Sector != 0) throw new ArgumentOutOfRangeException(nameof(maxExtent));
        var rootPath = Path.GetFullPath(gameFolder);
        var sfo = SfoFile.Read(Path.Combine(rootPath, "PS3_GAME", "PARAM.SFO"))
            ?? throw new IsoBuildException(IsoBuildProblem.NotAGameFolder, Say.In("A pasta não tem PS3_GAME\\PARAM.SFO.", "The folder has no PS3_GAME\\PARAM.SFO.", "La carpeta no tiene PS3_GAME\\PARAM.SFO."));
        var id = sfo.FirstOrDefault(f => f.Key == "TITLE_ID").Value?.Trim() ?? "";
        if (!TitleIdShape().IsMatch(id)) throw new IsoBuildException(IsoBuildProblem.NotAGameFolder, Say.In("O PARAM.SFO da pasta não tem o identificador do jogo.", "The folder's PARAM.SFO does not have the game's identifier.", "El PARAM.SFO de la carpeta no tiene el identificador del juego."));
        var title = sfo.FirstOrDefault(f => f.Key == "TITLE").Value?.Trim() ?? "";

        var layout = new Ps3IsoLayout { TitleId = id, Title = title, MaxExtent = maxExtent };
        Scan(rootPath, layout, ct);
        Place(layout);
        layout.Head = BuildHead(layout);
        return layout;
    }

    // ---------------------------------------------------------------- leitura da pasta

    private static void Scan(string rootPath, Ps3IsoLayout layout, CancellationToken ct)
    {
        var root = new Dir { Name = "", FullPath = rootPath, Parent = 1, Modified = Directory.GetLastWriteTimeUtc(rootPath) };
        layout.Dirs.Add(root);
        // Em largura: a tabela de caminhos do formato pede as pastas na ordem do número da pasta-mãe.
        for (var i = 0; i < layout.Dirs.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var dir = layout.Dirs[i];
            var entries = new DirectoryInfo(dir.FullPath).EnumerateFileSystemInfos()
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var isUpdate = dir.Name.Equals("PS3_UPDATE", StringComparison.OrdinalIgnoreCase);
            // Atalho não é seguido (poderia dar a volta em si mesmo), e pular calado daria uma imagem com um buraco.
            if (entries.FirstOrDefault(e => (e.Attributes & FileAttributes.ReparsePoint) != 0) is { } link)
                throw new IsoBuildException(IsoBuildProblem.Link, link.FullName);
            var joined = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in entries.OfType<FileInfo>())
            {
                if (isUpdate) { layout.SkippedUpdateFiles++; continue; }
                var name = file.Name;
                var sources = new List<string> { file.FullName };
                long size = file.Length;
                if (name.EndsWith(".66600", StringComparison.Ordinal))
                {
                    // Arquivo grande que veio de um disco FAT32 partido em pedaços: volta a ser um só.
                    name = name[..^6];
                    for (var n = 1; n < 100; n++)
                    {
                        var part = new FileInfo(Path.Combine(dir.FullPath, $"{name}.666{n:00}"));
                        if (!part.Exists) break;
                        sources.Add(part.FullName);
                        joined.Add(part.Name);
                        size += part.Length;
                    }
                }
                else if (SplitPart().IsMatch(name))
                {
                    // Os pedaços vêm depois do .66600 na ordem; o que nenhum .66600 juntou está sem o começo ou depois de um buraco.
                    if (!joined.Contains(name)) throw new IsoBuildException(IsoBuildProblem.MissingPart, file.FullName);
                    continue;
                }
                CheckName(name, file.FullName);
                dir.Files.Add(new Item { Name = name, Sources = sources, Size = size, Modified = file.LastWriteTimeUtc });
                layout.FileCount++;
            }

            foreach (var sub in entries.OfType<DirectoryInfo>())
            {
                CheckName(sub.Name, sub.FullName);
                if (layout.Dirs.Count >= MaxFolders) throw new IsoBuildException(IsoBuildProblem.TooManyFolders, Say.In($"A pasta tem mais de {MaxFolders} pastas dentro.", $"The folder has more than {MaxFolders} folders inside.", $"La carpeta contiene más de {MaxFolders} carpetas."));
                var child = new Dir { Name = sub.Name, FullPath = sub.FullName, Parent = i + 1, Modified = sub.LastWriteTimeUtc };
                dir.Dirs.Add(child);
                layout.Dirs.Add(child);
            }
        }
    }

    private static void CheckName(string name, string fullPath)
    {
        if (name.Length > MaxNameChars || Encoding.UTF8.GetByteCount(name) > MaxNameBytes)
            throw new IsoBuildException(IsoBuildProblem.NameTooLong, fullPath);
    }

    // ---------------------------------------------------------------- lugar de cada coisa

    private static int Even(int n) => n + (n & 1);

    /// <summary>Nome na árvore principal: como está, com as letras sem acento em maiúsculas.</summary>
    private static byte[] PrimaryName(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        for (var i = 0; i < bytes.Length; i++) if (bytes[i] is >= (byte)'a' and <= (byte)'z') bytes[i] -= 32;
        return bytes;
    }

    private static byte[] JolietName(string name) => Encoding.BigEndianUnicode.GetBytes(name);

    private static byte[] Versioned(byte[] name, bool joliet)
    {
        ReadOnlySpan<byte> tail = joliet ? [0, (byte)';', 0, (byte)'1'] : [(byte)';', (byte)'1'];
        var full = new byte[name.Length + tail.Length];
        name.CopyTo(full, 0);
        tail.CopyTo(full.AsSpan(name.Length));
        return full;
    }

    /// <summary>Um registro de pasta: 33 bytes, o nome, e seis bytes vazios como o makeps3iso deixa.</summary>
    private static int RecordLength(int nameBytes) => Even(33 + nameBytes + 6);

    private static int Parts(long size, uint maxExtent) => size == 0 ? 1 : (int)((size + maxExtent - 1) / maxExtent);

    /// <summary>Os comprimentos dos registros de uma pasta, na ordem em que são gravados: ".", "..", arquivos, pastas.</summary>
    private static IEnumerable<int> RecordLengths(Dir dir, bool joliet, uint maxExtent)
    {
        yield return RecordLength(1);
        yield return RecordLength(1);
        foreach (var f in dir.Files)
        {
            var len = RecordLength(Versioned(joliet ? JolietName(f.Name) : PrimaryName(f.Name), joliet).Length);
            for (var p = Parts(f.Size, maxExtent); p > 0; p--) yield return len;
        }
        foreach (var d in dir.Dirs) yield return RecordLength((joliet ? JolietName(d.Name) : PrimaryName(d.Name)).Length);
    }

    /// <summary>Um registro nunca atravessa a divisa entre dois setores.</summary>
    private static int Advance(int pos, int length) => pos % Sector + length > Sector ? (pos / Sector + 1) * Sector : pos;

    private static uint SectorsFor(IEnumerable<int> lengths)
    {
        var pos = 0;
        foreach (var len in lengths) pos = Advance(pos, len) + len;
        return (uint)((pos + Sector - 1) / Sector);
    }

    private static int PathTableBytes(Ps3IsoLayout layout, bool joliet) =>
        layout.Dirs.Sum(d => Even(8 + (d.Name.Length == 0 ? 1 : (joliet ? JolietName(d.Name) : PrimaryName(d.Name)).Length)));

    private static uint ToSectors(long bytes) => checked((uint)((bytes + Sector - 1) / Sector));

    private static void Place(Ps3IsoLayout layout)
    {
        var tableL = ToSectors(PathTableBytes(layout, false));
        var tableJ = ToSectors(PathTableBytes(layout, true));
        var lba = Math.Max(FoldersAt, PathTablesAt + 2 * tableL + 2 * tableJ);
        foreach (var d in layout.Dirs)
        {
            d.PrimarySectors = SectorsFor(RecordLengths(d, false, layout.MaxExtent));
            d.PrimaryLba = lba;
            lba = checked(lba + d.PrimarySectors);
        }
        foreach (var d in layout.Dirs)
        {
            d.JolietSectors = SectorsFor(RecordLengths(d, true, layout.MaxExtent));
            d.JolietLba = lba;
            lba = checked(lba + d.JolietSectors);
        }
        layout.FirstFileSector = lba;
        foreach (var f in layout.Dirs.SelectMany(d => d.Files))
        {
            f.Lba = lba;
            lba = checked(lba + ToSectors(f.Size));
        }
        layout.TotalSectors = lba;
    }

    // ---------------------------------------------------------------- cabeçalho, tabelas e pastas

    private static void Both32(Span<byte> at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(at, value);
        BinaryPrimitives.WriteUInt32BigEndian(at[4..], value);
    }

    private static void Both16(Span<byte> at, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(at, value);
        BinaryPrimitives.WriteUInt16BigEndian(at[2..], value);
    }

    private static void Record(Span<byte> at, int length, uint lba, uint size, DateTime utc, byte flags, ReadOnlySpan<byte> name)
    {
        at[0] = (byte)length;
        Both32(at[2..], lba);
        Both32(at[10..], size);
        at[18] = (byte)Math.Clamp(utc.Year - 1900, 0, 255);
        at[19] = (byte)utc.Month;
        at[20] = (byte)utc.Day;
        at[21] = (byte)utc.Hour;
        at[22] = (byte)utc.Minute;
        at[23] = (byte)utc.Second;
        at[25] = flags;
        Both16(at[28..], 1);
        at[32] = (byte)name.Length;
        name.CopyTo(at[33..]);
    }

    private static byte[] BuildHead(Ps3IsoLayout layout)
    {
        var head = new byte[(long)layout.FirstFileSector * Sector];
        var root = layout.Dirs[0];

        // Setores 0 e 1: o que faz o PS3 tratar a imagem como disco de jogo.
        BinaryPrimitives.WriteUInt32BigEndian(head, 1);                                   // uma faixa de setores sem cifra
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(8), 0);                         // do primeiro setor
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), layout.TotalSectors - 1);  // ao último
        Encoding.ASCII.GetBytes("PlayStation3").CopyTo(head, Sector);
        head.AsSpan(Sector + 0x10, 0x20).Fill(0x20);
        Encoding.ASCII.GetBytes(layout.TitleId[..4] + "-" + layout.TitleId[4..]).CopyTo(head, Sector + 0x10);
        RandomNumberGenerator.Fill(head.AsSpan(Sector + 0x40, 0x1B0));
        RandomNumberGenerator.Fill(head.AsSpan(Sector + 0x1F0, 0x10));

        var tableL = ToSectors(PathTableBytes(layout, false));
        var tableJ = ToSectors(PathTableBytes(layout, true));
        uint l0 = PathTablesAt, l1 = l0 + tableL, j0 = l1 + tableL, j1 = j0 + tableJ;
        var stamp = Encoding.ASCII.GetBytes(DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "00");
        var never = Encoding.ASCII.GetBytes("0000000000000000");

        for (var tree = 0; tree < 2; tree++)
        {
            var joliet = tree == 1;
            var d = head.AsSpan((16 + tree) * Sector, Sector);
            d[0] = (byte)(joliet ? 2 : 1);
            Encoding.ASCII.GetBytes("CD001").CopyTo(d[1..]);
            d[6] = 1;
            var blank = (byte)(joliet ? 0 : 0x20);
            byte[] Text(string s) => joliet ? Encoding.BigEndianUnicode.GetBytes(s) : Encoding.ASCII.GetBytes(s);
            d.Slice(8, 32).Fill(blank);
            d.Slice(40, 32).Fill(blank);
            Text("PS3VOLUME").CopyTo(d[40..]);
            Both32(d[80..], layout.TotalSectors);
            if (joliet) { d[88] = 0x25; d[89] = 0x2F; d[90] = 0x40; }   // nomes em dois bytes por letra
            Both16(d[120..], 1);
            Both16(d[124..], 1);
            Both16(d[128..], Sector);
            Both32(d[132..], (uint)PathTableBytes(layout, joliet));
            BinaryPrimitives.WriteUInt32LittleEndian(d[140..], joliet ? j0 : l0);
            BinaryPrimitives.WriteUInt32BigEndian(d[148..], joliet ? j1 : l1);
            Record(d[156..], 34, joliet ? root.JolietLba : root.PrimaryLba, (joliet ? root.JolietSectors : root.PrimarySectors) * Sector, root.Modified, 2, [0]);
            d.Slice(190, 128 * 4 + 37 * 3).Fill(blank);
            Text("PS3VOLUME").CopyTo(d[190..]);
            stamp.CopyTo(d[813..]);
            never.CopyTo(d[830..]);
            never.CopyTo(d[847..]);
            never.CopyTo(d[864..]);
            d[881] = 1;
        }
        var end = head.AsSpan(18 * Sector, Sector);
        end[0] = 255;
        Encoding.ASCII.GetBytes("CD001").CopyTo(end[1..]);
        end[6] = 1;

        // Tabelas de caminhos: a mesma lista de pastas quatro vezes (duas árvores, duas ordens de bytes).
        foreach (var (at, joliet, big) in new[] { (l0, false, false), (l1, false, true), (j0, true, false), (j1, true, true) })
        {
            var pos = (int)at * Sector;
            foreach (var dir in layout.Dirs)
            {
                var name = dir.Name.Length == 0 ? [0] : joliet ? JolietName(dir.Name) : PrimaryName(dir.Name);
                var lba = joliet ? dir.JolietLba : dir.PrimaryLba;
                head[pos] = (byte)name.Length;
                if (big)
                {
                    BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(pos + 2), lba);
                    BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(pos + 6), (ushort)dir.Parent);
                }
                else
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(pos + 2), lba);
                    BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(pos + 6), (ushort)dir.Parent);
                }
                name.CopyTo(head, pos + 8);
                pos += Even(8 + name.Length);
            }
        }

        foreach (var joliet in new[] { false, true })
        {
            foreach (var dir in layout.Dirs)
            {
                var parent = layout.Dirs[dir.Parent - 1];
                uint Lba(Dir x) => joliet ? x.JolietLba : x.PrimaryLba;
                uint Bytes(Dir x) => (joliet ? x.JolietSectors : x.PrimarySectors) * Sector;
                var start = (int)Lba(dir) * Sector;
                var pos = 0;
                void Put(uint lba, uint size, DateTime when, byte flags, ReadOnlySpan<byte> name)
                {
                    var len = RecordLength(name.Length);
                    pos = Advance(pos, len);
                    Record(head.AsSpan(start + pos), len, lba, size, when, flags, name);
                    pos += len;
                }
                Put(Lba(dir), Bytes(dir), dir.Modified, 2, [0]);
                Put(Lba(parent), Bytes(parent), parent.Modified, 2, [1]);
                foreach (var f in dir.Files)
                {
                    var name = Versioned(joliet ? JolietName(f.Name) : PrimaryName(f.Name), joliet);
                    var parts = Parts(f.Size, layout.MaxExtent);
                    var left = f.Size;
                    for (var p = 0; p < parts; p++)
                    {
                        var size = (uint)Math.Min(left, layout.MaxExtent);
                        // Todo trecho menos o último avisa que o arquivo continua no registro seguinte.
                        Put(f.Lba + (uint)p * (layout.MaxExtent / Sector), size, f.Modified, (byte)(p + 1 < parts ? 0x80 : 0), name);
                        left -= size;
                    }
                }
                foreach (var sub in dir.Dirs) Put(Lba(sub), Bytes(sub), sub.Modified, 2, joliet ? JolietName(sub.Name) : PrimaryName(sub.Name));
            }
        }
        return head;
    }

    // ---------------------------------------------------------------- gravação

    /// <summary>
    /// Grava a imagem em <paramref name="isoPath"/>, que não pode existir. Enquanto grava, o arquivo tem ".part" no fim do
    /// nome; cancelado ou com erro, esse arquivo é apagado.
    /// </summary>
    public static async Task WriteAsync(Ps3IsoLayout layout, string isoPath, IProgress<double>? progress, CancellationToken ct)
    {
        if (File.Exists(isoPath)) throw new IOException(Say.In("Já existe um arquivo com este nome.", "A file with this name already exists.", "Ya existe un archivo con este nombre."));
        var part = isoPath + ".part";
        var total = Math.Max(1, layout.IsoBytes);
        long done = 0;
        var buffer = new byte[1 << 20];
        var zeros = new byte[Sector];
        try
        {
            await using (var iso = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
            {
                await iso.WriteAsync(layout.Head, ct);
                done = layout.Head.Length;
                progress?.Report((double)done / total);
                foreach (var f in layout.Dirs.SelectMany(d => d.Files))
                {
                    ct.ThrowIfCancellationRequested();
                    if (iso.Position != (long)f.Lba * Sector) throw new InvalidOperationException(Say.In("A gravação saiu do lugar planejado.", "The writing left its planned place.", "La escritura se salió del lugar previsto."));
                    long written = 0;
                    foreach (var source in f.Sources)
                    {
                        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
                        int n;
                        while ((n = await input.ReadAsync(buffer, ct)) > 0)
                        {
                            written += n;
                            if (written > f.Size) throw new IsoBuildException(IsoBuildProblem.SourceChanged, source);
                            await iso.WriteAsync(buffer.AsMemory(0, n), ct);
                            done += n;
                            progress?.Report((double)done / total);
                        }
                    }
                    if (written != f.Size) throw new IsoBuildException(IsoBuildProblem.SourceChanged, f.Sources[0]);
                    var pad = (int)((Sector - written % Sector) % Sector);
                    if (pad > 0) { await iso.WriteAsync(zeros.AsMemory(0, pad), ct); done += pad; }
                }
                if (iso.Position != layout.IsoBytes) throw new InvalidOperationException(Say.In("A imagem saiu com tamanho diferente do planejado.", "The image came out with a size different from the planned one.", "La imagen quedó con un tamaño distinto del previsto."));
                await iso.FlushAsync(ct);
            }
            File.Move(part, isoPath);
            progress?.Report(1);
        }
        catch
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
