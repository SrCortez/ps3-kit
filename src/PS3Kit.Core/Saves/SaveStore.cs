using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Saves;

/// <summary>Cópia de arquivos de save, nos dois sentidos. Na prática o FTP do console.</summary>
public interface ISaveFiles : IAsyncDisposable
{
    Task DownloadAsync(string remotePath, Stream to, CancellationToken ct);
    /// <summary>Grava por cima do que houver.</summary>
    Task UploadAsync(Stream from, string remotePath, CancellationToken ct);
    Task EnsureDirAsync(string dir);
}

/// <summary>Um save no console.</summary>
/// <param name="Dir">Nome da pasta do save.</param>
/// <param name="CopyProtected">A ficha do save diz que ele tem trava de cópia; null = a página não informou.</param>
public sealed record SaveInfo(string User, string Dir, string? Title, string? Detail, DateTime? Modified, bool? CopyProtected = null)
{
    public string RemoteDir => SaveStore.SaveDir(User, Dir);
}

/// <summary>A ficha que vai dentro do zip.</summary>
public sealed record SaveManifest(string User, string Dir, string? Title, DateTime SavedAt, DateTime? ConsoleDate);

/// <summary>Um zip de save já conferido: a ficha e os arquivos (nomes simples).</summary>
public sealed record SaveBackup(string ZipPath, SaveManifest Manifest, IReadOnlyList<string> Files);

/// <summary>O zip não é um save guardado por este programa, ou o save no console não tem a forma esperada.</summary>
public sealed class SaveFormatException(string message) : Exception(message);

/// <summary>Listar, guardar e devolver saves. Nunca toca nada fora de <c>/dev_hdd0/home/&lt;usuário&gt;/savedata/</c>.</summary>
public static class SaveStore
{
    public const string HomeRoot = "/dev_hdd0/home/";
    public const string ManifestName = "ps3kit-save.json";
    public const long MaxZipBytes = 2L << 30;
    public const int MaxFiles = 512;

    private static readonly Regex UserRx = new(@"^[0-9]{8}\z", RegexOptions.Compiled);
    private static readonly Regex DirRx = new(@"^[A-Z0-9_-]{1,64}\z", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static bool IsUser(string user) => UserRx.IsMatch(user);
    public static bool IsSaveDir(string dir) => DirRx.IsMatch(dir);

    /// <summary>Nome de arquivo simples: sem barra, sem subir de pasta, sem caractere de controle.</summary>
    public static bool IsPlainFileName(string name) =>
        name.Length is > 0 and <= 128 && name != "." && name != ".." && !name.Contains("..", StringComparison.Ordinal)
        && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0 && !name.Any(char.IsControl);

    public const int MaxIconBytes = 1 << 20;

    /// <summary>
    /// A imagem do save (<c>ICON0.PNG</c>), para a lista. Null quando o save não tem imagem, ela passa de 1 MB ou o console
    /// recusou; queda de rede sobe como erro, para quem chama parar de pedir.
    /// </summary>
    public static async Task<byte[]?> IconAsync(ISaveFiles files, SaveInfo save, CancellationToken ct)
    {
        using var memory = new MemoryStream();
        try
        {
            await files.DownloadAsync(save.RemoteDir + "ICON0.PNG", new Capped(memory, MaxIconBytes), ct);
        }
        catch (Exception e) when (e is not (OperationCanceledException or IOException or TimeoutException or System.Net.Sockets.SocketException or PS3Kit.Core.WebMan.WebManUnreachableException))
        {
            return null;   // no such file, refused, or bigger than an icon has any reason to be
        }
        return memory.Length > 0 ? memory.ToArray() : null;
    }

    /// <summary>Lets through at most <paramref name="max"/> bytes; more than that is not an icon.</summary>
    private sealed class Capped(Stream inner, int max) : Stream
    {
        private long _written;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
        {
            _written += count;
            if (_written > max) throw new InvalidDataException("icon too big");
            inner.Write(buffer, offset, count);
        }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            Write(buffer, offset, count);
            return Task.CompletedTask;
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            Write(buffer.ToArray(), 0, buffer.Length);
            return ValueTask.CompletedTask;
        }
    }

    public static string SaveDir(string user, string dir)
    {
        if (!IsUser(user) || !IsSaveDir(dir)) throw new SaveFormatException(Say.In("usuário ou pasta de save com nome fora do padrão do PS3", "user or save folder with a name outside the PS3's pattern", "el nombre del usuario o de la carpeta de la partida no sigue el formato de la PS3"));
        return $"{HomeRoot}{user}/savedata/{dir}/";
    }

    public static async Task<IReadOnlyList<string>> UsersAsync(IWebMan web, CancellationToken ct)
    {
        var entries = await web.ListAsync(HomeRoot.TrimEnd('/'), ct);
        return entries.Where(e => e.IsFolder && IsUser(e.Name)).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    /// <summary>Os saves de um usuário. Usuário sem pasta de saves = lista vazia.</summary>
    public static async Task<IReadOnlyList<SaveInfo>> ListAsync(IWebMan web, string user, CancellationToken ct)
    {
        if (!IsUser(user)) return [];
        IReadOnlyList<RemoteEntry> entries;
        try { entries = await web.ListAsync($"{HomeRoot}{user}/savedata", ct); }
        catch (WebManUnreachableException e) when (e.StatusCode is not null) { return []; }

        var saves = new List<SaveInfo>();
        foreach (var entry in entries.Where(e => e.IsFolder && IsSaveDir(e.Name)).OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            IReadOnlyDictionary<string, string> sfo;
            // Sem "?" no endereço: nessa página "?CAMPO=valor" altera o arquivo.
            try { sfo = PageParser.Sfo(await web.GetAsync($"/view.ps3{HomeRoot}{user}/savedata/{entry.Name}/PARAM.SFO", ct)); }
            catch (WebManUnreachableException e) when (e.StatusCode is not null) { sfo = new Dictionary<string, string>(); }
            saves.Add(new SaveInfo(user, entry.Name, Field(sfo, "TITLE"), Field(sfo, "SUB_TITLE"), entry.Modified, CopyProtected(sfo)));
        }
        return saves;
    }

    private static string? Field(IReadOnlyDictionary<string, string> sfo, string name) =>
        sfo.TryGetValue(name, out var v) && v.Length > 0 ? v : null;

    /// <summary>O bit 0 do campo ATTRIBUTE é a trava de cópia. A página pode mostrar o número em decimal ou hexadecimal.</summary>
    private static bool? CopyProtected(IReadOnlyDictionary<string, string> sfo)
    {
        if (Field(sfo, "ATTRIBUTE") is not { } raw) return null;
        var text = raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? raw[2..] : raw;
        return uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n) ? (n & 1) == 1 : null;
    }

    /// <summary>
    /// Guarda o save num zip em <paramref name="folder"/>. O zip só ganha o nome final depois que todos os arquivos vieram com o
    /// tamanho que o console listou; qualquer falha apaga o que foi escrito.
    /// </summary>
    public static async Task<string> BackupAsync(IWebMan web, ISaveFiles files, SaveInfo save, string folder, DateTime now, CancellationToken ct)
    {
        var dir = save.RemoteDir;
        var entries = await web.ListAsync(dir.TrimEnd('/'), ct);
        if (entries.Any(e => e.IsFolder)) throw new SaveFormatException(Say.In("o save tem uma subpasta dentro; o PS3 Kit só guarda saves no formato normal do PS3", "the save has a subfolder inside; PS3 Kit only keeps saves in the normal PS3 format", "la partida tiene una subcarpeta; PS3 Kit solo guarda partidas con el formato normal de la PS3"));
        var list = entries.Where(e => !e.IsFolder).ToList();
        if (list.Count == 0) throw new SaveFormatException(Say.In("a pasta do save está vazia no console", "the save folder is empty on the console", "la carpeta de la partida está vacía en la consola"));
        if (list.Count > MaxFiles || list.Any(e => !IsPlainFileName(e.Name)) || list.Any(e => e.Name.Equals(ManifestName, StringComparison.OrdinalIgnoreCase)))
            throw new SaveFormatException(Say.In("o save tem arquivos com nome fora do padrão", "the save has files with unexpected names", "la partida tiene archivos con nombres inesperados"));

        Directory.CreateDirectory(folder);
        var final = Path.Combine(folder, $"{save.Dir}_{now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)}.zip");
        var part = final + ".part";
        var ok = false;
        try
        {
            await using (var stream = new FileStream(part, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (var file in list)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry(file.Name, CompressionLevel.Optimal);
                    await using var to = new CountingStream(entry.Open());
                    await files.DownloadAsync(dir + file.Name, to, ct);
                    // O tamanho da listagem é arredondado; o exato vem da página de detalhes do arquivo.
                    var expected = await PageParser.ExactSizeAsync(web, dir + file.Name, ct)
                        ?? throw new IOException(Say.In($"o console não informou o tamanho de {file.Name}; sem isso não dá para garantir que a cópia veio inteira", $"the console did not give the size of {file.Name}; without it there is no way to be sure the copy is complete", $"la consola no indicó el tamaño de {file.Name}; sin ese dato no hay forma de garantizar que la copia esté completa"));
                    if (to.Written != expected)
                        throw new IOException(Say.In($"o arquivo {file.Name} veio com {to.Written} bytes; o console diz que ele tem {expected}", $"the file {file.Name} arrived with {to.Written} bytes; the console says it has {expected}", $"el archivo {file.Name} llegó con {to.Written} bytes; la consola dice que tiene {expected}"));
                }
                var manifest = zip.CreateEntry(ManifestName);
                await using var m = manifest.Open();
                await JsonSerializer.SerializeAsync(m, new SaveManifest(save.User, save.Dir, save.Title, now, save.Modified), Json, ct);
            }
            File.Move(part, final, overwrite: false);
            ok = true;
            return final;
        }
        finally
        {
            if (!ok) TryDelete(part);
        }
    }

    /// <summary>Confere um zip antes de qualquer coisa ir para o console. Qualquer entrada estranha recusa o zip inteiro.</summary>
    public static SaveBackup ReadBackup(string zipPath)
    {
        try
        {
            if (new FileInfo(zipPath).Length > MaxZipBytes) throw new SaveFormatException(Say.In("o arquivo é grande demais para ser um save", "the file is too large to be a save", "el archivo es demasiado grande para ser una partida"));
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.Entries.Count > MaxFiles + 1) throw new SaveFormatException(Say.In("o zip tem arquivos demais para ser um save", "the zip has too many files to be a save", "el zip tiene demasiados archivos para ser una partida"));
            if (zip.Entries.Any(e => !IsPlainFileName(e.FullName)))
                throw new SaveFormatException(Say.In("o zip tem pasta ou caminho dentro; não é um save guardado pelo PS3 Kit", "the zip has a folder or a path inside; it is not a save kept by PS3 Kit", "el zip tiene una carpeta o una ruta dentro; no es una partida guardada con PS3 Kit"));
            if (zip.Entries.Sum(e => e.Length) > MaxZipBytes) throw new SaveFormatException(Say.In("o conteúdo do zip é grande demais para ser um save", "the contents of the zip are too large to be a save", "el contenido del zip es demasiado grande para ser una partida"));
            var cards = zip.Entries.Where(e => e.FullName == ManifestName).ToList();
            if (cards.Count > 1) throw new SaveFormatException(Say.In("o zip tem arquivos repetidos", "the zip has repeated files", "el zip tiene archivos repetidos"));
            var entry = cards.FirstOrDefault()
                ?? throw new SaveFormatException(Say.In("o zip não tem a ficha do PS3 Kit; não é um save guardado por este programa", "the zip lacks PS3 Kit's card; it is not a save kept by this program", "al zip le falta la ficha de PS3 Kit; no es una partida guardada con este programa"));
            SaveManifest? manifest;
            using (var m = entry.Open()) manifest = JsonSerializer.Deserialize<SaveManifest>(m, Json);
            if (manifest is null || manifest.User is null || manifest.Dir is null || !IsUser(manifest.User) || !IsSaveDir(manifest.Dir))
                throw new SaveFormatException(Say.In("a ficha do save está incompleta", "the save's card is incomplete", "la ficha de la partida está incompleta"));
            var names = zip.Entries.Select(e => e.FullName).Where(n => n != ManifestName).ToList();
            if (names.Count == 0) throw new SaveFormatException(Say.In("o zip não tem os arquivos do save", "the zip does not have the files of the save", "el zip no tiene los archivos de la partida"));
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count) throw new SaveFormatException(Say.In("o zip tem arquivos repetidos", "the zip has repeated files", "el zip tiene archivos repetidos"));
            // Cada arquivo é aberto até o fim e conferido antes de qualquer um ir para o console: um zip estragado
            // descoberto no meio da devolução deixaria o save do console meio novo, meio velho.
            foreach (var e in zip.Entries.Where(e => e.FullName != ManifestName))
                if (!IsIntact(e)) throw new SaveFormatException(Say.In($"o arquivo {e.FullName} dentro do zip está estragado; este save guardado não serve mais", $"the file {e.FullName} inside the zip is damaged; this kept save can no longer be used", $"el archivo {e.FullName} del zip está dañado; esta copia de la partida ya no sirve"));
            return new SaveBackup(zipPath, manifest, names);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            throw new SaveFormatException(Say.In("o arquivo não abre como um save guardado pelo PS3 Kit (não é um zip, ou está estragado)", "the file does not open as a save kept by PS3 Kit (it is not a zip, or it is damaged)", "el archivo no se abre como una partida guardada con PS3 Kit (no es un zip o está dañado)"));
        }
    }

    /// <summary>O save que já está no console no lugar para onde este zip voltaria; null se não há.</summary>
    public static async Task<SaveInfo?> ExistingAsync(IWebMan web, SaveBackup backup, CancellationToken ct) =>
        (await ListAsync(web, backup.Manifest.User, ct)).FirstOrDefault(s => s.Dir == backup.Manifest.Dir);

    /// <summary>
    /// Devolve o save à mesma pasta do mesmo usuário, gravando por cima dos arquivos de mesmo nome. Quem chama já perguntou,
    /// se havia save lá. Arquivo que está no console e não está no zip fica como está.
    /// </summary>
    public static async Task RestoreAsync(ISaveFiles files, SaveBackup backup, CancellationToken ct)
    {
        var checkedAgain = ReadBackup(backup.ZipPath);   // o arquivo pode ter mudado desde a leitura
        var dir = SaveDir(checkedAgain.Manifest.User, checkedAgain.Manifest.Dir);
        await files.EnsureDirAsync(dir);
        using var zip = ZipFile.OpenRead(checkedAgain.ZipPath);
        foreach (var name in checkedAgain.Files)
        {
            ct.ThrowIfCancellationRequested();
            await using var from = zip.GetEntry(name)!.Open();
            await files.UploadAsync(from, dir + name, ct);
        }
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        var c = (uint)i;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    /// <summary>Descompacta a entrada inteira e compara tamanho e soma (CRC-32) com o que o zip declara.</summary>
    private static bool IsIntact(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        var buffer = new byte[81920];
        var crc = 0xFFFFFFFFu;
        long total = 0;
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += n;
            if (total > MaxZipBytes) return false;
            for (var i = 0; i < n; i++) crc = CrcTable[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
        }
        return total == entry.Length && (crc ^ 0xFFFFFFFFu) == entry.Crc32;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Conta o que passou, para conferir com o tamanho que o console listou.</summary>
    private sealed class CountingStream(Stream inner) : Stream
    {
        public long Written { get; private set; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => Written;
        public override long Position { get => Written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { inner.Write(buffer, offset, count); Written += count; }
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            await inner.WriteAsync(buffer, ct);
            Written += buffer.Length;
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { await inner.DisposeAsync(); await base.DisposeAsync(); }
    }
}
