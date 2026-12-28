using System.Text;

namespace PS3Kit.Core.Tools;

/// <summary>Um arquivo ou pasta dentro de uma imagem de disco. Um arquivo acima de 4 GB vem em vários trechos.</summary>
public sealed record IsoEntry(string Path, bool IsDirectory, long Size, IReadOnlyList<(long Offset, long Length)> Extents);

public sealed class IsoFormatException(string message) : Exception(message);

/// <summary>
/// Lê uma imagem de disco no formato ISO 9660 (o dos discos de PS1, PS2, PSP e PS3) e extrai o conteúdo para uma pasta.
/// Só lê a imagem. Usa os nomes longos (Joliet) quando a imagem os tem. Não decripta nada: jogo de PS3 tirado de disco
/// original sai com os arquivos como estão na imagem.
/// </summary>
public static class IsoImage
{
    private const int Sector = 2048;
    public const int MaxEntries = 200_000;
    private const int MaxDepth = 32;

    public static IReadOnlyList<IsoEntry> Read(string isoPath, CancellationToken ct = default)
    {
        using var file = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(file, ct);
    }

    /// <summary>Teto para a soma das listas de pastas de uma imagem. Uma imagem de verdade usa poucos MB.</summary>
    public const long MaxDirectoryBytes = 256L * 1024 * 1024;

    public static IReadOnlyList<IsoEntry> Read(Stream iso, CancellationToken ct = default)
    {
        byte[]? primary = null, joliet = null;
        var block = new byte[Sector];
        for (var lba = 16; lba < 16 + 64; lba++)
        {
            if (!ReadAt(iso, (long)lba * Sector, block)) break;
            if (Encoding.ASCII.GetString(block, 1, 5) != "CD001") break;
            if (block[0] == 255) break;
            if (block[0] == 1) primary ??= (byte[])block.Clone();
            // Joliet: descritor suplementar com uma das três sequências de escape de UCS-2.
            if (block[0] == 2 && block[88] == 0x25 && block[89] == 0x2F && block[90] is 0x40 or 0x43 or 0x45) joliet ??= (byte[])block.Clone();
        }
        var descriptor = joliet ?? primary ?? throw new IsoFormatException(Say.In("O arquivo não é uma imagem de disco ISO 9660.", "The file is not an ISO 9660 disc image.", "El archivo no es una imagen de disco ISO 9660."));
        var unicode = joliet is not null;

        var entries = new List<IsoEntry>();
        var seen = new HashSet<long>();
        var root = Record(descriptor.AsSpan(156, 34), unicode);
        long budget = MaxDirectoryBytes;
        Walk(iso, root.Lba, root.Length, "", 0, unicode, entries, seen, ref budget, ct);
        return entries;
    }

    private static void Walk(Stream iso, long lba, long length, string prefix, int depth, bool unicode, List<IsoEntry> entries, HashSet<long> seen, ref long budget, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (depth > MaxDepth) throw new IsoFormatException(Say.In("A imagem tem pastas dentro de pastas além do razoável.", "The image has folders nested beyond reason.", "La imagen tiene demasiadas carpetas unas dentro de otras."));
        if (!seen.Add(lba)) throw new IsoFormatException(Say.In("A imagem tem uma pasta que aponta para si mesma.", "The image has a folder that points to itself.", "La imagen tiene una carpeta que apunta a sí misma."));
        if (length <= 0 || length > 64L * 1024 * 1024 || lba * Sector + length > iso.Length) throw new IsoFormatException(Say.In("A imagem tem uma pasta com tamanho inválido.", "The image has a folder with an invalid size.", "La imagen tiene una carpeta con un tamaño no válido."));

        // Pastas que se sobrepõem passariam pela conferência de "aponta para si mesma" e fariam ler o disco por horas.
        if ((budget -= length) < 0) throw new IsoFormatException(Say.In("A imagem tem listas de pastas grandes demais para ser um disco de verdade.", "The image has folder lists too large to be a real disc.", "La imagen tiene listas de carpetas demasiado grandes para ser un disco real."));
        var data = new byte[length];
        if (!ReadAt(iso, lba * Sector, data)) throw new IsoFormatException(Say.In("A imagem está cortada.", "The image is cut short.", "La imagen está cortada."));

        var dirs = new List<(string Path, long Lba, long Length)>();
        string? pendingName = null;
        var pending = new List<(long, long)>();
        var pos = 0;
        while (pos < data.Length)
        {
            int len = data[pos];
            if (len == 0) { pos = (pos / Sector + 1) * Sector; continue; }   // o registro não cruza setor
            if (len < 34 || pos + len > data.Length) throw new IsoFormatException(Say.In("A imagem tem um registro de pasta inválido.", "The image has an invalid folder record.", "La imagen tiene un registro de carpeta no válido."));
            var r = Record(data.AsSpan(pos, len), unicode);
            pos += len;
            if (r.Name is null) continue;   // "." e ".."

            var name = Safe(r.Name);
            var path = prefix + name;
            if (r.IsDirectory)
            {
                entries.Add(new IsoEntry(path, true, 0, []));
                dirs.Add((path + "/", r.Lba, r.Length));
            }
            else
            {
                if (r.Lba * Sector + r.Length > iso.Length) throw new IsoFormatException(Say.In($"A imagem está cortada: \"{path}\" passa do fim do arquivo.", $"The image is cut short: \"{path}\" goes past the end of the file.", $"La imagen está cortada: \"{path}\" sobrepasa el final del archivo."));
                if (pendingName is not null && pendingName != path) throw new IsoFormatException(Say.In("A imagem tem um arquivo em trechos fora de ordem.", "The image has a file with its pieces out of order.", "La imagen tiene un archivo con sus partes desordenadas."));
                pendingName = path;
                pending.Add((r.Lba * Sector, r.Length));
                if (r.MoreExtents) continue;
                entries.Add(new IsoEntry(path, false, pending.Sum(e => e.Item2), pending.ToList()));
                pendingName = null;
                pending.Clear();
            }
            if (entries.Count > MaxEntries) throw new IsoFormatException(Say.In("A imagem tem arquivos demais.", "The image has too many files.", "La imagen tiene demasiados archivos."));
        }
        if (pendingName is not null) throw new IsoFormatException(Say.In("A imagem tem um arquivo em trechos sem o último.", "The image has a file in pieces without the last one.", "La imagen tiene un archivo en partes al que le falta la última."));
        data = null!;   // a lista desta pasta já foi lida: não segura a memória enquanto as de dentro são abertas
        foreach (var d in dirs) Walk(iso, d.Lba, d.Length, d.Path, depth + 1, unicode, entries, seen, ref budget, ct);
    }

    private readonly record struct Rec(long Lba, long Length, bool IsDirectory, bool MoreExtents, string? Name);

    private static Rec Record(ReadOnlySpan<byte> r, bool unicode)
    {
        long lba = BitConverter.ToUInt32(r.Slice(2, 4));
        long length = BitConverter.ToUInt32(r.Slice(10, 4));
        var flags = r[25];
        int nameLen = r[32];
        if (33 + nameLen > r.Length) throw new IsoFormatException(Say.In("A imagem tem um nome de arquivo inválido.", "The image has an invalid file name.", "La imagen tiene un nombre de archivo no válido."));
        var raw = r.Slice(33, nameLen);
        string? name;
        if (nameLen == 1 && raw[0] is 0 or 1) name = null;
        else
        {
            name = unicode ? Encoding.BigEndianUnicode.GetString(raw) : Encoding.ASCII.GetString(raw);
            var version = name.LastIndexOf(';');
            if (version > 0) name = name[..version];
            if (!unicode && name.EndsWith('.')) name = name[..^1];   // "ARQUIVO.;1" é um nome sem extensão
        }
        return new Rec(lba, length, (flags & 2) != 0, (flags & 0x80) != 0, name);
    }

    /// <summary>O nome vem da imagem, que pode ter sido montada por qualquer um: nada de subir de pasta nem de nome que o Windows recusa.</summary>
    private static string Safe(string name)
    {
        var clean = new string(name.Select(c => c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' || char.IsControl(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
        if (clean.Length == 0 || clean is "." or "..") throw new IsoFormatException(Say.In("A imagem tem um arquivo com nome inválido.", "The image has a file with an invalid name.", "La imagen tiene un archivo con un nombre no válido."));
        var stem = clean.Split('.')[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]))) clean = "_" + clean;
        return clean;
    }

    public static long TotalBytes(IReadOnlyList<IsoEntry> entries) => entries.Sum(e => e.Size);

    /// <summary>
    /// Extrai tudo para <paramref name="destination"/>, que não pode existir ou tem de estar vazia (nada é gravado por cima).
    /// Cancelado ou com erro, o que já saiu fica na pasta; quem chama decide se apaga.
    /// </summary>
    public static async Task ExtractAsync(string isoPath, IReadOnlyList<IsoEntry> entries, string destination, IProgress<double>? progress, CancellationToken ct)
    {
        var root = Path.GetFullPath(destination);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException(Say.In("A pasta de destino não está vazia.", "The destination folder is not empty.", "La carpeta de destino no está vacía."));
        Directory.CreateDirectory(root);
        var total = Math.Max(1, TotalBytes(entries));
        long done = 0;
        var buffer = new byte[1 << 20];
        await using var iso = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.GetFullPath(Path.Combine(root, entry.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IsoFormatException(Say.In("A imagem tem um caminho que sai da pasta de destino.", "The image has a path that leaves the destination folder.", "La imagen tiene una ruta que se sale de la carpeta de destino."));
            if (entry.IsDirectory) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, true);
            foreach (var (offset, length) in entry.Extents)
            {
                iso.Seek(offset, SeekOrigin.Begin);
                var left = length;
                while (left > 0)
                {
                    var n = await iso.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, left)), ct);
                    if (n == 0) throw new IsoFormatException(Say.In("A imagem está cortada.", "The image is cut short.", "La imagen está cortada."));
                    await output.WriteAsync(buffer.AsMemory(0, n), ct);
                    left -= n;
                    done += n;
                    progress?.Report((double)done / total);
                }
            }
        }
        progress?.Report(1);
    }

    private static bool ReadAt(Stream s, long offset, byte[] into)
    {
        if (offset + into.Length > s.Length) return false;
        s.Seek(offset, SeekOrigin.Begin);
        s.ReadExactly(into);
        return true;
    }
}
