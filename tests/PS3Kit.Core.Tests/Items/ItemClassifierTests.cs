using PS3Kit.Core.Items;

namespace PS3Kit.Core.Tests.Items;

public sealed class ItemClassifierTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-" + Guid.NewGuid().ToString("N"));

    public ItemClassifierTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private string Make(string name, int size = 10)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, new byte[size]);
        return p;
    }

    [Fact]
    public void Build_GameFolderWithAShortcutToAnotherFolder_IsRefused_BecauseItWouldArriveIncomplete()
    {
        var game = Path.Combine(_dir, "Jogo com Atalho");
        Directory.CreateDirectory(Path.Combine(game, "PS3_GAME", "USRDIR"));
        File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "PARAM.SFO"), new byte[10]);
        var elsewhere = Directory.CreateDirectory(Path.Combine(_dir, "fora")).FullName;
        File.WriteAllBytes(Path.Combine(elsewhere, "dados.bin"), new byte[50]);
        var link = Path.Combine(game, "PS3_GAME", "USRDIR", "dados");
        using (var mk = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{elsewhere}\"")
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!)
            mk.WaitForExit();
        if (!Directory.Exists(link)) return;   // a máquina não deixou criar a junção: nada a conferir aqui

        var r = ItemClassifier.Build([game]);

        Assert.Empty(r.Items);
        Assert.Contains("incompleto", Assert.Single(r.Rejected).Reason);
        Directory.Delete(link);
    }

    [Fact]
    public void Build_FolderOverTheFileLimit_SaysSoOnce_AndStopsReadingTheSisterFolders()
    {
        var root = Path.Combine(_dir, "muitos");
        foreach (var sub in new[] { "a", "b", "c" })
        {
            Directory.CreateDirectory(Path.Combine(root, sub));
            for (var i = 0; i < 900; i++) File.WriteAllBytes(Path.Combine(root, sub, $"{i}.txt"), []);
        }

        var r = ItemClassifier.Build([root]);

        Assert.Single(r.Rejected, x => x.Reason.Contains("mais de 2000"));
    }

    [Fact]
    public void Build_FolderWithAPs3GameInside_IsOneItemForTheGamesFolder_WithTheSizeOfEverything()
    {
        var game = Path.Combine(_dir, "Jogo em Pasta");
        Directory.CreateDirectory(Path.Combine(game, "PS3_GAME", "USRDIR"));
        File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "PARAM.SFO"), new byte[10]);
        File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "USRDIR", "EBOOT.BIN"), new byte[90]);

        var r = ItemClassifier.Build([game]);

        var item = Assert.Single(r.Items);
        Assert.Equal((ItemKind.GameFolder, "Jogo em Pasta", 100L, "/dev_hdd0/GAMES/"), (item.Kind, item.Title, item.SizeBytes, item.RemoteDir));
        Assert.Equal(game, item.LocalPath);
        Assert.Empty(r.Rejected);
    }

    [Fact]
    public void Build_AnyOtherFolder_GivesTheFilesInsideIt_AndTheGamesInItsSubfolders()
    {
        var folder = Path.Combine(_dir, "leva");
        Directory.CreateDirectory(Path.Combine(folder, "sub", "Jogo B", "PS3_GAME"));
        File.WriteAllBytes(Path.Combine(folder, "a.pkg"), new byte[10]);
        File.WriteAllBytes(Path.Combine(folder, "sub", "tema.p3t"), new byte[10]);
        File.WriteAllBytes(Path.Combine(folder, "sub", "Jogo B", "PS3_GAME", "PARAM.SFO"), new byte[10]);
        File.WriteAllBytes(Path.Combine(folder, "leia.txt"), new byte[10]);

        var r = ItemClassifier.Build([folder]);

        Assert.Equal([ItemKind.Package, ItemKind.GameFolder, ItemKind.Theme], r.Items.OrderBy(i => i.Kind == ItemKind.Package ? 0 : i.Kind == ItemKind.GameFolder ? 1 : 2).Select(i => i.Kind));
        Assert.Single(r.Rejected);   // the .txt
    }

    [Fact]
    public void Build_EmptyFolder_AndGameFolderWithAccents_AreRefusedWithTheReason()
    {
        var empty = Path.Combine(_dir, "vazia");
        Directory.CreateDirectory(empty);
        var accents = Path.Combine(_dir, "Jogo Ação");
        Directory.CreateDirectory(Path.Combine(accents, "PS3_GAME"));
        File.WriteAllBytes(Path.Combine(accents, "PS3_GAME", "PARAM.SFO"), new byte[10]);

        var r = ItemClassifier.Build([empty, accents]);

        Assert.Empty(r.Items);
        Assert.Equal(2, r.Rejected.Count);
        Assert.Contains(r.Rejected, x => x.Reason.Contains("vazia"));
        Assert.Contains(r.Rejected, x => x.Reason.Contains("acentos"));
    }

    [Fact]
    public void Build_CoverOfAnImageThatStillNeedsTheQuestion_WaitsForIt_InsteadOfBeingRefused()
    {
        var iso = Make("Desconhecida.iso", 4096);
        var cover = Make("Desconhecida.jpg", 10);

        var r = ItemClassifier.Build([iso, cover]);

        Assert.Empty(r.Rejected);
        Assert.Equal([iso], r.Unknown);
        Assert.Equal([(cover, iso)], r.PendingCovers);
        var disc = ItemClassifier.As(iso, ItemKind.Ps2Iso);
        var sent = ItemClassifier.CoverFor(disc, cover);
        Assert.Equal((cover, disc.RemoteDir, 2, 10L, disc.GameKey), (sent.LocalPath, sent.RemoteDir, sent.Part, sent.SizeBytes, sent.GameKey));
    }

    [Fact]
    public void Build_CoverBesideTheImage_GoesAlong_WithoutBeingPicked()
    {
        var bin = Make("Jogo.BIN.ENC", 100);
        var cover = Make("Jogo.jpg", 20);
        Make("Jogo.png", 30);    // one cover is enough: .jpg comes first
        Make("Outra.jpg", 40);   // another name: not this game's

        var r = ItemClassifier.Build([bin]);

        Assert.Equal([(bin, 1), (cover, 2)], r.Items.Select(i => (i.LocalPath, i.Part)));
        Assert.All(r.Items, i => Assert.Equal(ItemClassifier.Ps2Dir, i.RemoteDir));
        Assert.Empty(r.Rejected);
    }

    [Fact]
    public void Build_CoverPickedByHand_IsTheOnlyOne_EvenWithAnotherBesideTheImage()
    {
        var bin = Make("Jogo.BIN.ENC", 100);
        Make("Jogo.jpg", 20);
        var picked = Make("Jogo.png", 30);

        var r = ItemClassifier.Build([bin, picked]);

        Assert.Equal([bin, picked], r.Items.Select(i => i.LocalPath));
    }

    [Fact]
    public void Build_CoverBesideAnImageThatNeedsTheQuestion_WaitsForTheAnswer()
    {
        var iso = Make("Desconhecida.iso", 4096);
        var cover = Make("Desconhecida.jpg", 10);

        var r = ItemClassifier.Build([iso]);

        Assert.Equal([(cover, iso)], r.PendingCovers);
        Assert.Empty(r.Rejected);
    }

    [Fact]
    public void Build_PackagesAndThemes_DoNotPullImagesBesideThem()
    {
        var pkg = Make("Jogo.pkg", 100);
        var theme = Make("Tema.p3t", 100);
        Make("Jogo.jpg");
        Make("Tema.jpg");

        var r = ItemClassifier.Build([pkg, theme]);

        Assert.Equal(2, r.Items.Count);
        Assert.Empty(r.Rejected);
    }

    [Fact]
    public void Build_CompressedFile_IsRefused_SayingWhatToDo()
    {
        var r = ItemClassifier.Build([Make("jogos.zip"), Make("outro.RAR")]);
        Assert.Empty(r.Items);
        Assert.All(r.Rejected, x => Assert.Contains("Extraia no computador", x.Reason));
    }

    [Fact]
    public void Build_OrdersPartsNumerically()
    {
        var paths = new[] { Make("10 - X.pkg"), Make("2 - X.pkg"), Make("1 - X.pkg") };
        var r = ItemClassifier.Build(paths);
        Assert.Empty(r.Rejected);
        Assert.Equal(new[] { 1, 2, 10 }, r.Items.Select(i => i.Part));
        Assert.All(r.Items, i => Assert.Equal("X", i.GameKey));
    }

    [Fact]
    public void Build_PartOneNotConfusedWithEleven()
    {
        var r = ItemClassifier.Build(new[] { Make("Jogo Parte 11.pkg"), Make("Jogo Parte 1.pkg") });
        Assert.Equal(new[] { 1, 11 }, r.Items.Select(i => i.Part));
        Assert.Single(r.Items.Select(i => i.GameKey).Distinct());
    }

    [Fact]
    public void Build_ThemeGoesToThemeDir()
    {
        var r = ItemClassifier.Build(new[] { Make("tema.p3t") });
        var item = Assert.Single(r.Items);
        Assert.Equal(ItemKind.Theme, item.Kind);
        Assert.Equal("/dev_hdd0/theme/", item.RemoteDir);
    }

    [Fact]
    public void Build_SplitIsoKeepsOrder()
    {
        var paths = new[] { Make("Jogo.iso.10"), Make("Jogo.iso.2"), Make("Jogo.iso.0"), Make("Jogo.iso.1") };
        var r = ItemClassifier.Build(paths);
        Assert.Equal(new[] { 1, 2, 3, 11 }, r.Items.Select(i => i.Part));
        Assert.Equal(new[] { "Jogo.iso.0", "Jogo.iso.1", "Jogo.iso.2", "Jogo.iso.10" },
            r.Items.Select(i => Path.GetFileName(i.LocalPath)));
        Assert.All(r.Items, i =>
        {
            Assert.Equal(ItemKind.Ps3Iso, i.Kind);
            Assert.Equal("/dev_hdd0/PS3ISO/", i.RemoteDir);
            Assert.Equal("Jogo", i.GameKey);
        });
    }

    [Fact]
    public void Build_UnknownExtensionIsRejected()
    {
        var r = ItemClassifier.Build(new[] { Make("lixo.txt"), Make("a.pkg"), Path.Combine(_dir, "nao-existe.pkg") });
        Assert.Single(r.Items);
        Assert.Equal(2, r.Rejected.Count);
        Assert.All(r.Rejected, x => Assert.False(string.IsNullOrWhiteSpace(x.Reason)));
    }

    [Fact]
    public void Build_PkgWithHeaderUsesContentIdAsGameKey()
    {
        var p = Path.Combine(_dir, "qualquer.pkg");
        File.WriteAllBytes(p, PkgHeaderTests.FakeHeader("UP0000-TEST00001_00-PS3KITTESTPKG000"));
        var item = Assert.Single(ItemClassifier.Build(new[] { p }).Items);
        Assert.Equal("UP0000-TEST00001_00-PS3KITTESTPKG000", item.GameKey);
        Assert.Equal("/dev_hdd0/packages/", item.RemoteDir);
        Assert.Equal(256, item.SizeBytes);
    }

    [Fact]
    public void Build_NumberedPartsWithDifferentContentIds_AreOneGameInOrder()
    {
        // Visto num jogo real em 5 partes: cada PKG tem um ContentId diferente (dados, correção, licença).
        // O número no nome do arquivo é o que diz que são partes do mesmo jogo, e em que ordem.
        var ids = new[] { "ZZ0000-TEST00001_00-PARTE00000000001", "MM0000-TEST00001_00-PARTE00000000002", "000000-TEST00001_00-LICENCA000000000" };
        var paths = new List<string>();
        for (var n = 3; n >= 1; n--)
        {
            var p = Path.Combine(_dir, $"{n} - Jogo Exemplo.pkg");
            File.WriteAllBytes(p, PkgHeaderTests.FakeHeader(ids[n - 1]));
            paths.Add(p);
        }
        var r = ItemClassifier.Build(paths);
        Assert.Equal(new[] { 1, 2, 3 }, r.Items.Select(i => i.Part));
        Assert.All(r.Items, i => Assert.Equal("Jogo Exemplo", i.GameKey));
    }

    [Fact]
    public void Build_HugeNumericPrefix_DoesNotThrow()
    {
        var r = ItemClassifier.Build(new[] { Make("20261210123456 - X.pkg"), Make("Y Parte 99999999999.pkg") });
        Assert.Empty(r.Rejected);
        Assert.Equal(2, r.Items.Count);
        Assert.All(r.Items, i => Assert.Equal(1, i.Part));
        Assert.Contains(r.Items, i => i.GameKey == "20261210123456 - X");
    }

    [Fact]
    public void Build_HugeIsoIndex_IsRejected()
    {
        var r = ItemClassifier.Build(new[] { Make("Jogo.iso.99999999999"), Make("Jogo.iso.0") });
        Assert.Single(r.Items);
        var rej = Assert.Single(r.Rejected);
        Assert.False(string.IsNullOrWhiteSpace(rej.Reason));
    }

    private string MakeBytes(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    [Fact]
    public void Iso_GoesToTheFolderOfItsConsole_ByContentNotByName()
    {
        var r = ItemClassifier.Build([
            MakeBytes("psp com nome de ps3.iso", IsoSnifferTests.Image("PSP GAME", null)),
            MakeBytes("tres.iso", IsoSnifferTests.Image(null, null, ps3: true)),
            MakeBytes("um.iso", IsoSnifferTests.Image("PLAYSTATION", "BOOT = x")),
        ]);

        Assert.Equal(
            [(ItemKind.PspIso, ItemClassifier.PspDir), (ItemKind.Ps3Iso, ItemClassifier.IsoDir), (ItemKind.Ps1Iso, ItemClassifier.Ps1Dir)],
            r.Items.Select(i => (i.Kind, i.RemoteDir)));
        Assert.Empty(r.Warnings);
        Assert.Empty(r.Unknown);
    }

    [Fact]
    public void Ps2PlainIso_IsSent_WithTheHenWarning_AndBinEncWithout()
    {
        var plain = MakeBytes("dois.iso", IsoSnifferTests.Image("PLAYSTATION", "BOOT2 = x"));
        var r = ItemClassifier.Build([plain, Make("Outro.BIN.ENC")]);

        Assert.All(r.Items, i => Assert.Equal((ItemKind.Ps2Iso, ItemClassifier.Ps2Dir), (i.Kind, i.RemoteDir)));
        Assert.Equal("Outro", r.Items.Single(i => i.LocalPath.EndsWith(".ENC")).Title);
        Assert.Equal((plain, ItemClassifier.Ps2PlainIso), Assert.Single(r.Warnings));
    }

    [Fact]
    public void UnknownIso_IsNotGuessed_ItIsAsked_AndTheAnswerBuildsTheItem()
    {
        var movie = Make("filme.iso", 50_000);
        var r = ItemClassifier.Build([movie]);

        Assert.Empty(r.Items);
        Assert.Empty(r.Rejected);
        Assert.Equal([movie], r.Unknown);

        var item = ItemClassifier.As(movie, ItemKind.DvdIso);
        Assert.Equal((ItemKind.DvdIso, ItemClassifier.DvdDir, "filme"), (item.Kind, item.RemoteDir, item.Title));
    }

    [Fact]
    public void Ps1Cue_BringsItsBins_AsOneGame_EvenIfOnlyTheCueWasAdded()
    {
        Make("Jogo (Track 1).bin", 100);
        Make("Jogo (Track 2).bin", 50);
        var cue = MakeBytes("Jogo.cue", System.Text.Encoding.ASCII.GetBytes(
            "FILE \"Jogo (Track 1).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\nFILE \"Jogo (Track 2).bin\" BINARY\r\n  TRACK 02 AUDIO\r\n"));

        var r = ItemClassifier.Build([cue, Path.Combine(_dir, "Jogo (Track 1).bin")]);

        Assert.Equal(["Jogo.cue", "Jogo (Track 1).bin", "Jogo (Track 2).bin"], r.Items.Select(i => Path.GetFileName(i.LocalPath)));
        Assert.All(r.Items, i => Assert.Equal((ItemKind.Ps1Iso, "Jogo", ItemClassifier.Ps1Dir), (i.Kind, i.GameKey, i.RemoteDir)));
        Assert.Equal([1, 2, 3], r.Items.Select(i => i.Part));
        Assert.Empty(r.Rejected);
    }

    [Fact]
    public void Ps1Cue_MissingBin_RejectsTheGame_WithTheMissingName()
    {
        var cue = MakeBytes("Jogo.cue", System.Text.Encoding.ASCII.GetBytes("FILE \"Jogo.bin\" BINARY\r\n"));
        var r = ItemClassifier.Build([cue]);

        Assert.Empty(r.Items);
        Assert.Contains("Jogo.bin", Assert.Single(r.Rejected).Reason);
    }

    [Fact]
    public void Ps1Cue_CannotPointOutsideItsFolder()
    {
        var outside = Path.Combine(Path.GetTempPath(), "ps3kit-fora-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(outside, [1]);
        try
        {
            var cue = MakeBytes("Jogo.cue", System.Text.Encoding.ASCII.GetBytes($"FILE \"{outside}\" BINARY\r\n"));
            var r = ItemClassifier.Build([cue]);
            Assert.Empty(r.Items);   // only the file name counts, and that name is not in the cue's folder
        }
        finally { File.Delete(outside); }
    }

    [Fact]
    public void Ps1BinWithoutCue_IsSent_WithAWarning_AndOtherBinIsRejected()
    {
        var ps1 = MakeBytes("Jogo.bin", IsoSnifferTests.Image("PLAYSTATION", "BOOT = x", 2352, 24));
        var other = Make("qualquer.bin", 100);

        var r = ItemClassifier.Build([ps1, other]);

        Assert.Equal(ItemKind.Ps1Iso, Assert.Single(r.Items).Kind);
        Assert.Equal((ps1, ItemClassifier.Ps1NoCue), Assert.Single(r.Warnings));
        Assert.Equal(other, Assert.Single(r.Rejected).Path);
    }

    [Fact]
    public void Cover_WithTheSameNameAsADisc_GoesWithIt_AndAloneIsRejected()
    {
        var iso = MakeBytes("Jogo.iso", IsoSnifferTests.Image(null, null, ps3: true));
        var cover = Make("Jogo.jpg", 2000);
        var lost = Make("Foto.png", 2000);

        var r = ItemClassifier.Build([cover, lost, iso]);

        Assert.Equal(["Jogo.iso", "Jogo.jpg"], r.Items.Select(i => Path.GetFileName(i.LocalPath)));
        Assert.All(r.Items, i => Assert.Equal((ItemKind.Ps3Iso, "Jogo", ItemClassifier.IsoDir), (i.Kind, i.GameKey, i.RemoteDir)));
        Assert.Equal([1, 2], r.Items.Select(i => i.Part));
        Assert.Equal(lost, Assert.Single(r.Rejected).Path);
    }
}
