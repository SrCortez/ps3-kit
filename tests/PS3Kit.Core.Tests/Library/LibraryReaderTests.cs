using PS3Kit.Core.Library;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Library;

public class LibraryReaderTests
{
    private sealed class Ps3(Dictionary<string, RemoteEntry[]> dirs) : IWebMan
    {
        public bool Silent;
        public readonly List<string> Gets = [];
        public Func<string, string> Page = _ => "";
        public readonly List<string> Reads = [];
        public byte[]? File;
        public Task<byte[]?> ReadFileAsync(string remotePath, CancellationToken ct) { Reads.Add(remotePath); return Task.FromResult(File); }
        public Task<WebManInfo?> ProbeAsync(CancellationToken ct) => Task.FromResult<WebManInfo?>(null);
        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) =>
            Silent ? throw new WebManUnreachableException("mudo")
            : dirs.TryGetValue(dir, out var e) ? Task.FromResult<IReadOnlyList<RemoteEntry>>(e)
            : throw new WebManUnreachableException("webMAN respondeu 404", statusCode: 404);
        public Task InstallAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => throw new NotSupportedException();
        public Task RefreshAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
        {
            if (Silent) throw new WebManUnreachableException("mudo");
            Gets.Add(pathAndQuery);
            return Task.FromResult(Page(pathAndQuery));
        }
    }

    private static string Fixture(string name) => PS3Kit.Core.Tests.WebMan.PageParserTests.Fixture(name);

    [Fact]
    public async Task Read_ListsEachKind_GroupsSplitImages_AndHidesCoversAsExtras()
    {
        var when = new DateTime(2026, 12, 1, 10, 0, 0);
        var ps3 = new Ps3(new()
        {
            ["/dev_hdd0/game"] = [new("BLUS12345", null, true, when), new("PKGLAUNCH", null, true), new("minha pasta", null, true), new("solto.txt", 5, false)],
            ["/dev_hdd0/PS3ISO"] = [new("Jogo.iso.1", 100, false), new("Jogo.iso.0", 200, false, when), new("Jogo.jpg", 9, false), new("Outro.iso", 50, false)],
            ["/dev_hdd0/packages"] = [new("a.pkg", 7, false)],
        });

        var items = await LibraryReader.ReadAsync(ps3, default);

        Assert.Equal(
            [(LibraryKind.Game, "BLUS12345"), (LibraryKind.Game, "PKGLAUNCH"), (LibraryKind.Ps3Iso, "Jogo.iso"), (LibraryKind.Ps3Iso, "Outro.iso"), (LibraryKind.Package, "a.pkg")],
            items.Select(i => (i.Kind, i.Name)));
        var split = items[2];
        Assert.Equal(["/dev_hdd0/PS3ISO/Jogo.iso.0", "/dev_hdd0/PS3ISO/Jogo.iso.1"], split.Paths);
        Assert.Equal(300, split.SizeBytes);
        Assert.Equal(when, split.Modified);
        Assert.Equal(["/dev_hdd0/PS3ISO/Jogo.jpg"], split.Extras);
        Assert.True(items[0].IsFolder);
        Assert.Null(items[0].SizeBytes);
    }

    [Fact]
    public async Task Read_Ps3Silent_Throws_SoTheScreenKeepsWhatItHad()
    {
        var ps3 = new Ps3(new()) { Silent = true };
        await Assert.ThrowsAsync<WebManUnreachableException>(() => LibraryReader.ReadAsync(ps3, default));
    }

    [Fact]
    public async Task GameTitle_PageCutBeforeTheName_ComesFromTheFileItself()
    {
        // Visto no console: a página da ficha para num campo comprido, antes de TITLE.
        var ps3 = new Ps3(new()) { Page = _ => "<table><tr><td align=top>APP_VER<td>01.00</tr><tr><td align=top>CATEGORY<td>DG</tr></table>", File = Sfo("JOGO DE EXEMPLO") };

        Assert.Equal("JOGO DE EXEMPLO", await LibraryReader.GameTitleAsync(ps3, "NPXX12345", default));
        Assert.Equal(["/dev_hdd0/game/NPXX12345/PARAM.SFO"], ps3.Reads);
    }

    private static byte[] Sfo(string title)
    {
        var key = "TITLE\0"u8.ToArray();
        var val = System.Text.Encoding.UTF8.GetBytes(title + "\0");
        var data = new byte[20 + 16 + 8 + val.Length];
        "\0PSF"u8.CopyTo(data);
        BitConverter.GetBytes(0x101).CopyTo(data, 4);
        BitConverter.GetBytes(36).CopyTo(data, 8);      // tabela de nomes
        BitConverter.GetBytes(44).CopyTo(data, 12);     // tabela de dados
        BitConverter.GetBytes(1).CopyTo(data, 16);
        BitConverter.GetBytes((ushort)0).CopyTo(data, 20);
        BitConverter.GetBytes((ushort)0x0204).CopyTo(data, 22);
        BitConverter.GetBytes(val.Length).CopyTo(data, 24);
        BitConverter.GetBytes(val.Length).CopyTo(data, 28);
        BitConverter.GetBytes(0).CopyTo(data, 32);
        key.CopyTo(data, 36);
        val.CopyTo(data, 44);
        return data;
    }

    [Fact]
    public async Task GameTitle_ComesFromTheRealSfoPage_AndTheAddressNeverHasAQuestionMark()
    {
        var ps3 = new Ps3(new()) { Page = _ => Fixture("view-sfo-real-14750e.html") };

        Assert.Equal("JOGO DE EXEMPLO", await LibraryReader.GameTitleAsync(ps3, "BLUS12345", default));
        Assert.Equal(["/view.ps3/dev_hdd0/game/BLUS12345/PARAM.SFO"], ps3.Gets);
        Assert.Null(await LibraryReader.GameTitleAsync(ps3, "BLUS12345?TITLE=x", default));
        Assert.Null(await LibraryReader.GameTitleAsync(ps3, "../../x", default));
        Assert.Single(ps3.Gets);   // the odd ids never reached the console
    }

    [Fact]
    public async Task GameSize_ComesFromTheRealStatPage()
    {
        var ps3 = new Ps3(new()) { Page = _ => Fixture("stat-folder-real-14750e.html") };
        Assert.Equal(11_885_465_517, await LibraryReader.GameSizeAsync(ps3, "NPUB12345", default));
    }

    [Fact]
    public void Sfo_RealPage_HasTheFields()
    {
        var f = PageParser.Sfo(Fixture("view-sfo-real-14750e.html"));
        Assert.Equal(("JOGO DE EXEMPLO", "BLUS12345", "GD", "01.01"), (f["TITLE"], f["TITLE_ID"], f["CATEGORY"], f["APP_VER"]));
        Assert.Empty(PageParser.Sfo("<html>nada</html>"));
        Assert.Null(PageParser.StatBytes("<html>nada</html>"));
    }

    [Theory]
    [InlineData("/dev_hdd0/packages/a.pkg", true)]
    [InlineData("/dev_hdd0/PS3ISO/Jogo.iso.0", true)]
    [InlineData("/dev_hdd0/theme/x.p3t", true)]
    [InlineData("/dev_hdd0/game/BLUS12345", false)]
    [InlineData("/dev_hdd0/game/BLUS12345/PARAM.SFO", false)]
    [InlineData("/dev_hdd0/home/00000001/savedata/x", false)]
    [InlineData("/dev_hdd0/PS3ISO/", false)]
    [InlineData("/dev_hdd0/PS3ISO/sub/x.iso", false)]
    [InlineData("/dev_hdd0/PS3ISO/../game/x", false)]
    [InlineData("/dev_flash/x", false)]
    [InlineData("/dev_hdd0/packagesx/a.pkg", false)]
    [InlineData("", false)]
    public void IsRemovableFile_OnlyAFileDirectlyInAContentFolder(string path, bool ok) =>
        Assert.Equal(ok, LibraryReader.IsRemovableFile(path));

    [Fact]
    public async Task GameFolders_AreListed_AndTheFolderNameNeverReachesTheAddressRaw()
    {
        var ps3 = new Ps3(new() { ["/dev_hdd0/GAMES"] = [new("Jogo A", null, true), new("solto.txt", 5, false), new("x?TITLE=y#z", null, true)] });

        var items = await LibraryReader.ReadAsync(ps3, default);

        Assert.Equal(["Jogo A", "x?TITLE=y#z"], items.Select(i => i.Name).ToArray());
        Assert.All(items, i => Assert.True(i.IsFolder && i.Kind == LibraryKind.GameFolder));
        Assert.False(LibraryReader.IsRemovableFile("/dev_hdd0/GAMES/Jogo A"));

        await LibraryReader.FolderGameTitleAsync(ps3, "x?TITLE=y#z", default);
        await LibraryReader.FolderGameSizeAsync(ps3, "Jogo A", default);
        Assert.Null(await LibraryReader.FolderGameTitleAsync(ps3, "a/b", default));
        Assert.Null(await LibraryReader.FolderGameSizeAsync(ps3, "..", default));

        Assert.Equal(["/view.ps3/dev_hdd0/GAMES/x%3FTITLE%3Dy%23z/PS3_GAME/PARAM.SFO", "/stat.ps3/dev_hdd0/GAMES/Jogo%20A"], ps3.Gets);
    }

    [Fact]
    public async Task NamesThatDifferOnlyInCapitals_DoNotLoseTheWholeList()
    {
        var ps3 = new Ps3(new() { ["/dev_hdd0/PSXISO"] = [new("Jogo.cue", 1, false), new("JOGO.cue", 1, false), new("Jogo.bin", 1, false), new("Outro.iso", 7, false)] });
        Assert.Contains("Outro.iso", (await LibraryReader.ReadAsync(ps3, default)).Select(i => i.Name));
    }

    [Fact]
    public async Task Ps1CueAndItsBin_AreOneItem_SoNeitherIsRenamedOrRemovedAlone()
    {
        var ps3 = new Ps3(new() { ["/dev_hdd0/PSXISO"] = [new("Jogo.cue", 100, false), new("Jogo.bin", 5000, false), new("Jogo.jpg", 10, false), new("Outro.bin", 7, false)] });

        var items = await LibraryReader.ReadAsync(ps3, default);

        Assert.Equal(["Jogo.cue", "Outro.bin"], items.Select(i => i.Name).ToArray());
        Assert.Equal(["/dev_hdd0/PSXISO/Jogo.bin", "/dev_hdd0/PSXISO/Jogo.cue"], items[0].Paths.ToArray());
        Assert.Equal(5100, items[0].SizeBytes);
        Assert.Equal(["/dev_hdd0/PSXISO/Jogo.jpg"], items[0].Extras.ToArray());
        Assert.Equal(RenameProblem.SeveralParts, LibraryRename.Rename(items[0], "Novo").Problem);
    }

    [Fact]
    public void SplitImageWithOnePart_KeepsIsoInTheNameWhenRenamed()
    {
        var item = new LibraryItem(LibraryKind.Ps3Iso, "Jogo.iso", ["/dev_hdd0/PS3ISO/Jogo.iso.0"], 5, null);
        Assert.Equal("Jogo", LibraryRename.Stem(item));
        item = new LibraryItem(LibraryKind.Ps3Iso, "Jogo.iso", ["/dev_hdd0/PS3ISO/Jogo.iso.0"], 5, null);
        var plan = LibraryRename.Rename(item, "Novo Nome");
        Assert.Contains(plan.Pairs, m => m.To == "/dev_hdd0/PS3ISO/Novo Nome.iso.0");
    }
}
