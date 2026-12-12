using System.IO.Compression;
using System.Text;
using PS3Kit.Core.Saves;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Saves;

public sealed class SaveStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-saves-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 12, 12, 3, 4, 5);
    private static readonly DateTime OnConsole = new(2026, 12, 1, 20, 0, 0);
    private const string Save = "/dev_hdd0/home/00000001/savedata/BLUS12345-SAVE00";

    public SaveStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    /// <summary>A console: folders with their listing, and the bytes of each file.</summary>
    private sealed class Ps3 : IWebMan, ISaveFiles
    {
        public readonly Dictionary<string, List<RemoteEntry>> Dirs = new()
        {
            ["/dev_hdd0/home"] = [new("00000001", null, true), new("00000002", null, true), new("lixo", null, true), new("x.txt", 1, false)],
            ["/dev_hdd0/home/00000001/savedata"] = [new("BLUS12345-SAVE00", null, true, OnConsole), new("pasta estranha", null, true)],
            [Save] = [new("PARAM.SFO", 4, false), new("PARAM.PFD", 3, false), new("DATA.BIN", 6, false)],
        };
        public readonly Dictionary<string, byte[]> Files = new()
        {
            [Save + "/PARAM.SFO"] = [1, 2, 3, 4], [Save + "/PARAM.PFD"] = [5, 6, 7], [Save + "/DATA.BIN"] = [9, 9, 9, 9, 9, 9],
        };
        public readonly List<string> Gets = [];
        public readonly Dictionary<string, long> ExactSizes = [];
        public readonly List<string> Touched = [];
        public string? FailOn;

        public Task<WebManInfo?> ProbeAsync(CancellationToken ct) => Task.FromResult<WebManInfo?>(null);
        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) =>
            Dirs.TryGetValue(dir, out var e) ? Task.FromResult<IReadOnlyList<RemoteEntry>>(e) : throw new WebManUnreachableException("404", statusCode: 404);
        public Task InstallAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => throw new NotSupportedException();
        public Task RefreshAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
        {
            Gets.Add(pathAndQuery);
            if (pathAndQuery.StartsWith("/stat.ps3", StringComparison.Ordinal))
            {
                var path = pathAndQuery["/stat.ps3".Length..];
                var entry = Dirs[path[..path.LastIndexOf('/')]].Single(e => e.Name == path[(path.LastIndexOf('/') + 1)..]);
                // The listing rounds; the details page is exact (as on the real console).
                return Task.FromResult($"Size: 1 KB ({ExactSizes.GetValueOrDefault(entry.Name, entry.SizeBytes ?? 0)} bytes)");
            }
            return Task.FromResult("<table><tr><td align=top>ATTRIBUTE<td>00000001</tr><tr><td align=top>SUB_TITLE<td>Fase 3</tr><tr><td align=top>TITLE<td>Jogo de Exemplo</tr></table>");
        }

        public async Task DownloadAsync(string remotePath, Stream to, CancellationToken ct)
        {
            if (remotePath == FailOn) throw new IOException("caiu");
            await to.WriteAsync(Files[remotePath], ct);
        }
        public async Task UploadAsync(Stream from, string remotePath, CancellationToken ct)
        {
            using var m = new MemoryStream();
            await from.CopyToAsync(m, ct);
            Files[remotePath] = m.ToArray();
            Touched.Add(remotePath);
        }
        public Task EnsureDirAsync(string dir) { Touched.Add(dir); return Task.CompletedTask; }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private readonly Ps3 _ps3 = new();

    private async Task<SaveInfo> TheSave() => Assert.Single(await SaveStore.ListAsync(_ps3, "00000001", default));

    [Fact]
    public async Task Users_OnlyTheEightDigitFolders() =>
        Assert.Equal(["00000001", "00000002"], await SaveStore.UsersAsync(_ps3, default));

    [Fact]
    public async Task List_NameDetailDateAndCopyLock_AndNoQuestionMarkInTheAddress()
    {
        var save = await TheSave();
        Assert.Equal(("BLUS12345-SAVE00", "Jogo de Exemplo", "Fase 3", OnConsole, true), (save.Dir, save.Title, save.Detail, save.Modified!.Value, save.CopyProtected!.Value));
        Assert.DoesNotContain(_ps3.Gets, g => g.Contains('?'));
        Assert.Empty(await SaveStore.ListAsync(_ps3, "00000002", default));   // no savedata folder
        Assert.Empty(await SaveStore.ListAsync(_ps3, "../x", default));
    }

    [Fact]
    public async Task Backup_ZipHasEveryFileAndTheCard_AndNoPartFileIsLeft()
    {
        var path = await SaveStore.BackupAsync(_ps3, _ps3, await TheSave(), _dir, Now, default);

        Assert.Equal(Path.Combine(_dir, "BLUS12345-SAVE00_2026-12-12_030405.zip"), path);
        Assert.Equal([path], Directory.GetFiles(_dir));
        var backup = SaveStore.ReadBackup(path);
        Assert.Equal(["DATA.BIN", "PARAM.PFD", "PARAM.SFO"], backup.Files.Order());
        Assert.Equal(("00000001", "BLUS12345-SAVE00", "Jogo de Exemplo", Now, OnConsole),
            (backup.Manifest.User, backup.Manifest.Dir, backup.Manifest.Title, backup.Manifest.SavedAt, backup.Manifest.ConsoleDate!.Value));
        using var zip = ZipFile.OpenRead(path);
        using var m = new MemoryStream();
        zip.GetEntry("DATA.BIN")!.Open().CopyTo(m);
        Assert.Equal(new byte[] { 9, 9, 9, 9, 9, 9 }, m.ToArray());
    }

    [Fact]
    public async Task Backup_FailsInTheMiddle_OrSizeDiffers_LeavesNothingBehind()
    {
        var save = await TheSave();
        _ps3.FailOn = Save + "/DATA.BIN";
        await Assert.ThrowsAsync<IOException>(() => SaveStore.BackupAsync(_ps3, _ps3, save, _dir, Now, default));
        Assert.Empty(Directory.GetFiles(_dir));

        _ps3.FailOn = null;
        _ps3.Files[Save + "/DATA.BIN"] = [9];   // the console listed 6 bytes
        await Assert.ThrowsAsync<IOException>(() => SaveStore.BackupAsync(_ps3, _ps3, save, _dir, Now, default));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Backup_TheRoundedSizeOfTheListing_IsNotWhatIsChecked()
    {
        // As on the real console: the folder listing says "1 KB" for a file of 1.500 bytes.
        _ps3.Dirs[Save][2] = new RemoteEntry("DATA.BIN", 1024, false);
        _ps3.ExactSizes["DATA.BIN"] = 6;
        var path = await SaveStore.BackupAsync(_ps3, _ps3, await TheSave(), _dir, Now, default);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Backup_SaveWithASubfolder_IsRefused()
    {
        _ps3.Dirs[Save].Add(new RemoteEntry("sub", null, true));
        var save = await TheSave();
        await Assert.ThrowsAsync<SaveFormatException>(() => SaveStore.BackupAsync(_ps3, _ps3, save, _dir, Now, default));
    }

    [Fact]
    public async Task Restore_PutsTheFilesBackInTheSameFolderOfTheSameUser_AndTouchesNothingElse()
    {
        var path = await SaveStore.BackupAsync(_ps3, _ps3, await TheSave(), _dir, Now, default);
        _ps3.Files.Clear();

        var backup = SaveStore.ReadBackup(path);
        Assert.NotNull(await SaveStore.ExistingAsync(_ps3, backup, default));
        await SaveStore.RestoreAsync(_ps3, backup, default);

        Assert.Equal(new byte[] { 9, 9, 9, 9, 9, 9 }, _ps3.Files[Save + "/DATA.BIN"]);
        Assert.Equal(3, _ps3.Files.Count);   // the card of the zip does not go to the console
        Assert.All(_ps3.Touched, p => Assert.StartsWith(Save + "/", p));
    }

    private string Zip(params (string Name, string Text)[] entries)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(Encoding.UTF8.GetBytes(text));
        }
        return path;
    }

    private const string Card = """{"User":"00000001","Dir":"BLUS12345-SAVE00","Title":"Jogo","SavedAt":"2026-12-12T03:04:05","ConsoleDate":null}""";

    [Fact]
    public void ReadBackup_RefusesWhatIsNotASaveOfThisProgram()
    {
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip(("DATA.BIN", "x"))));                                      // no card
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card))));                          // card only
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card), ("../../game/X/EBOOT.BIN", "x"))));
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card), ("sub/DATA.BIN", "x"))));
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, "isto não é json"), ("DATA.BIN", "x"))));
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card.Replace("00000001", "../../..")), ("DATA.BIN", "x"))));
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card.Replace("BLUS12345-SAVE00", "../game")), ("DATA.BIN", "x"))));
        var notZip = Path.Combine(_dir, "x.zip");
        File.WriteAllText(notZip, "nada");
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(notZip));

        Assert.Equal(["DATA.BIN"], SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card), ("DATA.BIN", "x"))).Files);
    }

    [Fact]
    public void ReadBackup_TwoCards_OrAFileDamagedInsideTheZip_IsRefusedBeforeAnythingGoesToTheConsole()
    {
        Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(Zip((SaveStore.ManifestName, Card), (SaveStore.ManifestName, Card), ("DATA.BIN", "x"))));

        var path = Path.Combine(_dir, "estragado.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry(SaveStore.ManifestName).Open())) w.Write(Card);
            using (var w = new StreamWriter(zip.CreateEntry("DATA.BIN", System.IO.Compression.CompressionLevel.NoCompression).Open())) w.Write("CONTEUDO-DO-SAVE-0123456789");
        }
        Assert.Equal(["DATA.BIN"], SaveStore.ReadBackup(path).Files);
        var bytes = File.ReadAllBytes(path);
        var at = bytes.AsSpan().IndexOf("CONTEUDO-DO-SAVE"u8);
        Assert.True(at > 0);
        bytes[at + 3] ^= 0x01;
        File.WriteAllBytes(path, bytes);

        Assert.Contains("estragado", Assert.Throws<SaveFormatException>(() => SaveStore.ReadBackup(path)).Message);
    }

    [Theory]
    [InlineData("00000001", "BLUS12345-SAVE00", true)]
    [InlineData("0000001", "BLUS12345", false)]
    [InlineData("00000001", "../x", false)]
    [InlineData("00000001", "a b", false)]
    [InlineData("00000001/..", "BLUS12345", false)]
    public void SaveDir_OnlyThePs3Shape(string user, string dir, bool ok)
    {
        if (ok) Assert.Equal($"/dev_hdd0/home/{user}/savedata/{dir}/", SaveStore.SaveDir(user, dir));
        else Assert.Throws<SaveFormatException>(() => SaveStore.SaveDir(user, dir));
    }
}
