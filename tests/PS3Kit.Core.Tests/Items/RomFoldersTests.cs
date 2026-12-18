using PS3Kit.Core.Items;
using PS3Kit.Core.Library;

namespace PS3Kit.Core.Tests.Items;

public sealed class RomFoldersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ps3kit-roms").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private string Put(string relative, string text = "x")
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData("snes", "SNES")]
    [InlineData("Mega Drive", "MEGADRIVE")]
    [InlineData("MAME", "MAME")]
    [InlineData("Jogos", null)]
    [InlineData("PS3ISO", null)]   // disco de PlayStation tem pasta própria
    public void FolderName_TellsTheSystem(string name, string? system) => Assert.Equal(system, RomFolders.SystemOfFolder(name));

    [Fact]
    public void SystemFolder_SendsItsRoms_ZipIncluded_AndWarnsOnce()
    {
        Put("MAME/jogo.zip"); Put("MAME/outro.zip"); Put("MAME/leia.txt"); Put("snes/Jogo.sfc");

        var r = ItemClassifier.Build([_root]);

        Assert.All(r.Items, i => Assert.Equal(ItemKind.Rom, i.Kind));
        Assert.Equal(["/dev_hdd0/ROMS/MAME/", "/dev_hdd0/ROMS/MAME/", "/dev_hdd0/ROMS/SNES/"], r.Items.Select(i => i.RemoteDir));
        Assert.Equal(3, r.Items.Select(i => i.GameKey).Distinct().Count());   // uma que falhe não leva as outras
        Assert.Single(r.Rejected);   // o texto, contado num aviso só
        Assert.Equal(ItemClassifier.RomNeeds, Assert.Single(r.Warnings).Text);
    }

    [Fact]
    public void LooseFile_GoesByExtension_OnlyWhenThereIsNoDoubt()
    {
        var r = ItemClassifier.Build([Put("a.gba"), Put("b.zip"), Put("LEIAME.md"), Put("c.md", new string(' ', 0x100) + "SEGA MEGA DRIVE " + new string(' ', 64))]);
        Assert.Equal(["/dev_hdd0/ROMS/GBA/", "/dev_hdd0/ROMS/MEGADRIVE/"], r.Items.Select(i => i.RemoteDir).Order());
        Assert.Equal(["LEIAME.md", "b.zip"], r.Rejected.Select(x => Path.GetFileName(x.Path)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void PackagesAndThemes_InsideASystemFolder_KeepTheirWay()
    {
        Put("DOOM/jogo.pkg"); Put("DOOM/tema.p3t"); Put("DOOM/mapa.wad");
        var r = ItemClassifier.Build([Path.Combine(_root, "DOOM")]);
        Assert.Equal([ItemKind.Package, ItemKind.Theme, ItemKind.Rom], r.Items.Select(i => i.Kind).Order());
    }

    [Fact]
    public void CueAndBin_AreOneGame_AndSubfoldersJoinTheSystem()
    {
        Put("SEGACD/Jogo/Jogo.cue", "FILE \"Jogo.bin\" BINARY"); Put("SEGACD/Jogo/Jogo.bin");
        var r = ItemClassifier.Build([Path.Combine(_root, "SEGACD")]);
        Assert.Equal(2, r.Items.Count);
        Assert.Single(r.Items.Select(i => i.GameKey).Distinct());
        Assert.All(r.Items, i => Assert.Equal("/dev_hdd0/ROMS/SEGACD/", i.RemoteDir));
        Assert.Equal([1, 2], r.Items.Select(i => i.Part));
    }

    [Fact]
    public void SameNameFromTwoSubfolders_OnlyOneGoes_AndItIsSaid()
    {
        Put("NES/a/Jogo.nes"); Put("NES/b/Jogo.nes");
        var r = ItemClassifier.Build([Path.Combine(_root, "NES")]);
        Assert.Single(r.Items);
        Assert.Single(r.Rejected);
    }

    [Fact]
    public void FolderAndItsFile_PickedTogether_AreNotTwoItems()
    {
        var f = Put("GB/Jogo.gb");
        Assert.Single(ItemClassifier.Build([Path.Combine(_root, "GB"), f]).Items);
    }

    [Theory]
    [InlineData("/dev_hdd0/ROMS/SNES/Jogo.sfc", true)]
    [InlineData("/dev_hdd0/ROMS/snes/Jogo.sfc", true)]
    [InlineData("/dev_hdd0/ROMS/SNES/", false)]
    [InlineData("/dev_hdd0/ROMS/SNES", false)]
    [InlineData("/dev_hdd0/ROMS/SNES/sub/Jogo.sfc", false)]
    [InlineData("/dev_hdd0/ROMS/Outra/Jogo.sfc", false)]
    [InlineData("/dev_hdd0/ROMS/SNES/../x", false)]
    public void Library_RemovesOnlyARomFile(string path, bool ok) => Assert.Equal(ok, LibraryReader.IsRemovableFile(path));
}
