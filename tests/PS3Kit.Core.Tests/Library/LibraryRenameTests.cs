using PS3Kit.Core.Library;

namespace PS3Kit.Core.Tests.Library;

public sealed class LibraryRenameTests
{
    private static LibraryItem Iso(string name = "Jogo Velho.iso", params string[] extras) =>
        new(LibraryKind.Ps3Iso, name, ["/dev_hdd0/PS3ISO/" + name], 10, null, Extras: extras);

    private sealed class Ftp : IRemoteRename
    {
        public readonly HashSet<string> Existing = [];
        public readonly List<(string, string)> Renamed = [];
        public string? FailOn;
        public Task<bool> ExistsAsync(string path) => Task.FromResult(Existing.Contains(path));
        public Task RenameAsync(string from, string to)
        {
            if (from == FailOn) throw new IOException("recusado");
            Renamed.Add((from, to));
            return Task.CompletedTask;
        }
        public Task EnsureDirAsync(string dir) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public void Rename_KeepsTheFolderAndTheExtension_AndTakesTheCoverAlong()
    {
        var plan = LibraryRename.Rename(Iso("Jogo Velho.iso", "/dev_hdd0/PS3ISO/Jogo Velho.jpg"), "  Jogo Novo ");
        Assert.Equal(RenameProblem.None, plan.Problem);
        Assert.Equal([("/dev_hdd0/PS3ISO/Jogo Velho.iso", "/dev_hdd0/PS3ISO/Jogo Novo.iso"), ("/dev_hdd0/PS3ISO/Jogo Velho.jpg", "/dev_hdd0/PS3ISO/Jogo Novo.jpg")], plan.Pairs);
    }

    [Fact]
    public void Rename_EncryptedPs2_KeepsBothExtensions()
    {
        var item = new LibraryItem(LibraryKind.Ps2Iso, "Jogo.BIN.ENC", ["/dev_hdd0/PS2ISO/Jogo.BIN.ENC"], 1, null);
        Assert.Equal("Jogo", LibraryRename.Stem(item));
        Assert.Equal("/dev_hdd0/PS2ISO/Outro.BIN.ENC", LibraryRename.Rename(item, "Outro").Pairs[0].To);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("a\\b")]
    [InlineData("nome?")]
    [InlineData(".oculto")]
    [InlineData("fim.")]
    public void Rename_BadNames_AreRefused(string name) =>
        Assert.Equal(RenameProblem.BadName, LibraryRename.Rename(Iso(), name).Problem);

    [Fact]
    public void Rename_RefusesFolders_SplitImages_FilesOutsideTheContentFolders_AndTheSameName()
    {
        Assert.Equal(RenameProblem.NotAFile, LibraryRename.Rename(new LibraryItem(LibraryKind.Game, "BLUS12345", ["/dev_hdd0/game/BLUS12345"], null, null, true), "x").Problem);
        Assert.Equal(RenameProblem.SeveralParts, LibraryRename.Rename(new LibraryItem(LibraryKind.Ps3Iso, "a.iso", ["/dev_hdd0/PS3ISO/a.iso.0", "/dev_hdd0/PS3ISO/a.iso.1"], 1, null), "x").Problem);
        Assert.Equal(RenameProblem.WrongFolder, LibraryRename.Rename(new LibraryItem(LibraryKind.Package, "x", ["/dev_hdd0/home/00000001/x.pkg"], 1, null), "y").Problem);
        Assert.Equal(RenameProblem.SameName, LibraryRename.Rename(Iso(), "Jogo Velho").Problem);
        Assert.Equal(RenameProblem.BadName, LibraryRename.Rename(Iso(), new string('a', LibraryRename.MaxNameLength + 1)).Problem);
    }

    [Fact]
    public void Move_OnlyBetweenDiscFolders_KeepsTheName()
    {
        var item = Iso("Jogo.iso", "/dev_hdd0/PS3ISO/Jogo.png");
        Assert.DoesNotContain(LibraryKind.Ps3Iso, LibraryRename.MoveTargets(item));
        Assert.DoesNotContain(LibraryKind.Game, LibraryRename.MoveTargets(item));
        Assert.DoesNotContain(LibraryKind.Package, LibraryRename.MoveTargets(item));
        Assert.Contains(LibraryKind.Ps2Iso, LibraryRename.MoveTargets(item));

        Assert.Equal([("/dev_hdd0/PS3ISO/Jogo.iso", "/dev_hdd0/PS2ISO/Jogo.iso"), ("/dev_hdd0/PS3ISO/Jogo.png", "/dev_hdd0/PS2ISO/Jogo.png")],
            LibraryRename.Move(item, LibraryKind.Ps2Iso).Pairs);
        Assert.Equal(RenameProblem.WrongFolder, LibraryRename.Move(item, LibraryKind.Package).Problem);
        Assert.Empty(LibraryRename.MoveTargets(new LibraryItem(LibraryKind.Package, "p.pkg", ["/dev_hdd0/packages/p.pkg"], 1, null)));
    }

    [Fact]
    public async Task Apply_NeverWritesOverWhatIsThere()
    {
        var ftp = new Ftp();
        ftp.Existing.Add("/dev_hdd0/PS3ISO/Jogo Novo.jpg");   // even if it is only the cover
        var plan = LibraryRename.Rename(Iso("Jogo Velho.iso", "/dev_hdd0/PS3ISO/Jogo Velho.jpg"), "Jogo Novo");
        var e = await Assert.ThrowsAsync<RenameConflictException>(() => LibraryRename.ApplyAsync(ftp, plan));
        Assert.Equal("/dev_hdd0/PS3ISO/Jogo Novo.jpg", e.Path);
        Assert.Empty(ftp.Renamed);
    }

    [Fact]
    public async Task Apply_CoverRefused_ReportsOnlyWhatChanged()
    {
        var ftp = new Ftp { FailOn = "/dev_hdd0/PS3ISO/Jogo Velho.jpg" };
        var plan = LibraryRename.Rename(Iso("Jogo Velho.iso", "/dev_hdd0/PS3ISO/Jogo Velho.jpg"), "Jogo Novo");
        var done = await LibraryRename.ApplyAsync(ftp, plan);
        Assert.Equal([("/dev_hdd0/PS3ISO/Jogo Velho.iso", "/dev_hdd0/PS3ISO/Jogo Novo.iso")], done);
    }
}
