using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;

namespace PS3Kit.Core.Tests.Transfer;

/// <summary>Um arquivo nosso no PS3 só é continuado, ou dado por já enviado, quando veio deste mesmo arquivo do computador.</summary>
public sealed class SameFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ps3kit-same").FullName;
    private readonly SentRegistry _reg;
    private readonly FtpSenderTests.FakeFtpOps _ops = new();

    public SameFileTests() => _reg = new SentRegistry(Path.Combine(_dir, "enviados.json"));
    public void Dispose() => Directory.Delete(_dir, true);

    private FtpSender Sender() => new(_ops, _reg.IsOurs, [TimeSpan.Zero], _reg.CameFrom);

    private string Local(string name, byte fill, int size)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, size).ToArray());
        return path;
    }

    private async Task<string> Send(string path) => await Sender().SendAsync(path, "/p", new Progress<SendProgress>(), default,
        n => _reg.Add("/p/" + n, new FileInfo(path).Length, SourceStamp.Of(path)));

    [Theory]
    [InlineData(50_000)]   // maior que o antigo: era continuado e os dois se misturavam
    [InlineData(30_000)]   // do mesmo tamanho: era dado por já enviado
    [InlineData(10_000)]
    public async Task AnotherGameWithTheSameName_GetsItsOwnName_AndTheOldOneStays(int newSize)
    {
        await Send(Local("Jogo.iso", 1, 30_000));
        var name = await Send(Local("Jogo.iso", 2, newSize));

        Assert.Equal("Jogo (2).iso", name);
        Assert.All(_ops.Files["/p/Jogo.iso"], b => Assert.Equal(1, b));
        Assert.Equal(newSize, _ops.Files["/p/Jogo (2).iso"].Length);
        Assert.All(_ops.Files["/p/Jogo (2).iso"], b => Assert.Equal(2, b));
    }

    [Theory]
    [InlineData("Tema.p3t")]
    [InlineData("Jogo.jpg")]
    public async Task NewVersionOfAThemeOrCover_TakesThePlaceOfOurs(string file)
    {
        await Send(Local(file, 1, 30_000));
        var name = await Send(Local(file, 2, 50_000));

        Assert.Equal(file, name);
        Assert.Equal(Enumerable.Repeat((byte)2, 50_000), _ops.Files["/p/" + file]);
        Assert.Single(_ops.Files);
    }

    [Fact]
    public async Task ThemeThatIsNotOurs_IsNeverReplaced()
    {
        _ops.Files["/p/Tema.p3t"] = [9, 9];
        Assert.Equal("Tema (2).p3t", await Send(Local("Tema.p3t", 2, 100)));
        Assert.Equal(new byte[] { 9, 9 }, _ops.Files["/p/Tema.p3t"]);
    }

    [Fact]
    public async Task TheSameFileCopiedAgain_IsStillTheSame_AndResumes()
    {
        var path = Local("Jogo.iso", 1, 40_000);
        await Send(path);
        _ops.Files["/p/Jogo.iso"] = _ops.Files["/p/Jogo.iso"][..15_000];
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1));
        _ops.AppendOffsets.Clear();

        Assert.Equal("Jogo.iso", await Send(path));
        Assert.Equal(new long[] { 15_000 }, _ops.AppendOffsets);
    }

    [Fact]
    public void SentByAnOlderVersion_IsJudgedByTheSizeItHad()
    {
        var path = Local("Jogo.iso", 1, 40_000);
        _reg.Add("/p/Jogo.iso", 40_000);
        Assert.True(_reg.CameFrom("/p/Jogo.iso", path));
        _reg.Add("/p/Jogo.iso", 39_999);
        Assert.False(_reg.CameFrom("/p/Jogo.iso", path));
    }

    [Fact]
    public void Rename_KeepsTheOrigin_AcrossOpenings()
    {
        var path = Local("Jogo.iso", 1, 40_000);
        _reg.Add("/p/Jogo.iso", 40_000, SourceStamp.Of(path));
        _reg.Rename("/p/Jogo.iso", "/p/Novo.iso");
        _reg.Rename("/p/alheio.iso", "/p/outro.iso");
        var again = new SentRegistry(Path.Combine(_dir, "enviados.json"));
        Assert.True(again.CameFrom("/p/Novo.iso", path));
        Assert.False(again.IsOurs("/p/Jogo.iso"));
        Assert.False(again.IsOurs("/p/outro.iso"));
        Local("Jogo.iso", 2, 40_000);
        Assert.False(again.CameFrom("/p/Novo.iso", path));
    }

    [Fact]
    public void Stamp_SeesAChangeInTheMiddleOfABigFile_AndInAFolder()
    {
        var big = Path.Combine(_dir, "grande.iso");
        var data = new byte[5 << 20];
        File.WriteAllBytes(big, data);
        var before = SourceStamp.Of(big);
        data[data.Length / 2] = 1;
        File.WriteAllBytes(big, data);
        Assert.NotEqual(before, SourceStamp.Of(big));

        var game = Path.Combine(_dir, "Pasta");
        Directory.CreateDirectory(Path.Combine(game, "PS3_GAME"));
        File.WriteAllText(Path.Combine(game, "PS3_GAME", "PARAM.SFO"), "a");
        before = SourceStamp.Of(game);
        File.WriteAllText(Path.Combine(game, "dados.bin"), "12");
        Assert.NotEqual(before, SourceStamp.Of(game));
    }

    [Fact]
    public async Task GameFolderThatChanged_GetsItsOwnName_AndTheSameOneResumes()
    {
        var game = Path.Combine(_dir, "Pasta");
        Directory.CreateDirectory(Path.Combine(game, "PS3_GAME"));
        File.WriteAllText(Path.Combine(game, "PS3_GAME", "PARAM.SFO"), "a");
        var sender = new FolderSender(_ops, _reg.IsOurs, Sender(), [TimeSpan.Zero], _reg.CameFrom);
        Task<string> SendFolder() => sender.SendAsync(game, "/g", new Progress<SendProgress>(), default, n => _reg.Add("/g/" + n, 1, SourceStamp.Of(game)));

        Assert.Equal("Pasta", await SendFolder());
        Assert.Equal("Pasta", await SendFolder());
        File.WriteAllText(Path.Combine(game, "dados.bin"), "123");
        Assert.Equal("Pasta (2)", await SendFolder());
        Assert.Equal(3, _ops.Files.Count);
    }

    [Fact]
    public async Task LocalFileThatCannotBeRead_IsNotTakenForANetworkDrop()
    {
        var path = Local("Jogo.iso", 1, 1000);
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var e = await Assert.ThrowsAsync<LocalFileException>(() => Sender().SendAsync(path, "/p", new Progress<SendProgress>(), default));
        Assert.Equal(FailureKind.LocalFile, PartFailure.KindOf(e));
        Assert.Empty(_ops.AppendOffsets);
    }

    [Fact]
    public void RecordThatCannotBeWritten_DoesNotThrow_AndSaysSo()
    {
        var blocked = Path.Combine(_dir, "ocupado");
        File.WriteAllText(blocked, "");   // um arquivo onde a pasta deveria ser criada
        var reg = new SentRegistry(Path.Combine(blocked, "enviados.json"));
        reg.Add("/p/a", 1);
        Assert.True(reg.SaveFailed);
        Assert.True(reg.IsOurs("/p/a"));
    }
}
