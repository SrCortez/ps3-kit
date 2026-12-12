using PS3Kit.Core.Transfer;

namespace PS3Kit.Core.Tests.Transfer;

public sealed class FolderSenderTests : IDisposable
{
    private const string Games = "/dev_hdd0/GAMES/";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-folder-" + Guid.NewGuid().ToString("N"));
    private readonly string _game;
    private readonly FtpSenderTests.FakeFtpOps _ftp = new();
    private readonly HashSet<string> _ours = [];
    private readonly List<SendProgress> _progress = [];

    public FolderSenderTests()
    {
        _game = Path.Combine(_dir, "Jogo de Exemplo");
        Write("PS3_GAME/PARAM.SFO", 10);
        Write("PS3_GAME/USRDIR/EBOOT.BIN", 300);
        Write("PS3_GAME/USRDIR/dados/a.dat", 50);
        Write("PS3_DISC.SFB", 5);
    }

    private void Write(string relative, int size)
    {
        var path = Path.Combine(_game, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Range(0, size).Select(i => (byte)i).ToArray());
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class NoFiles : ISender
    {
        public string? Got;
        public Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
        {
            Got = localPath;
            return Task.FromResult(Path.GetFileName(localPath));
        }
    }

    private sealed class Sink(List<SendProgress> into) : IProgress<SendProgress>
    {
        public void Report(SendProgress value) => into.Add(value);
    }

    private FolderSender Sender(ISender? files = null) => new(_ftp, _ours.Contains, files ?? new NoFiles(), [TimeSpan.Zero]);

    private Task<string> Send(FolderSender? sender = null) =>
        (sender ?? Sender()).SendAsync(_game, Games, new Sink(_progress), CancellationToken.None, n => _ours.Add(Games + n));

    [Fact]
    public async Task SendsEveryFileToTheSameTreeOnThePs3_TheGameCardFirst()
    {
        var name = await Send();

        Assert.Equal("Jogo de Exemplo", name);
        Assert.Equal(
            ["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_DISC.SFB", "/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/PARAM.SFO",
             "/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/EBOOT.BIN", "/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/dados/a.dat"],
            _ftp.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(300, _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/EBOOT.BIN"].Length);
        Assert.Equal("/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/", _ftp.EnsuredDirs[0]);   // the card went first
        Assert.Equal(new SendProgress(365, 365, 0), _progress[^1]);
        Assert.All(_progress, sp => Assert.Equal(365, sp.Total));
    }

    [Fact]
    public async Task HalfCopiedFolderOfSomeoneElse_WithoutTheGameCard_IsLeftAloneToo()
    {
        _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/EBOOT.BIN"] = [9, 9];

        var name = await Send();

        Assert.Equal("Jogo de Exemplo (2)", name);
        Assert.Equal([9, 9], _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/EBOOT.BIN"]);
        Assert.DoesNotContain("/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/PARAM.SFO", _ftp.Files.Keys);
    }

    [Fact]
    public async Task FolderOfSomeoneElseOnThePs3_IsLeftAlone_AndOursGetsANumber()
    {
        _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/PARAM.SFO"] = [1, 2, 3];

        var name = await Send();

        Assert.Equal("Jogo de Exemplo (2)", name);
        Assert.Equal([1, 2, 3], _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/PARAM.SFO"]);
        Assert.Equal(10, _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo (2)/PS3_GAME/PARAM.SFO"].Length);
    }

    [Fact]
    public async Task OurHalfSentFolder_IsResumed_CompleteFilesSkipped_PartialContinued()
    {
        _ours.Add("/dev_hdd0/GAMES/Jogo de Exemplo");
        _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/PARAM.SFO"] = File.ReadAllBytes(Path.Combine(_game, "PS3_GAME", "PARAM.SFO"));
        _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/EBOOT.BIN"] = File.ReadAllBytes(Path.Combine(_game, "PS3_GAME", "USRDIR", "EBOOT.BIN"))[..120];

        var name = await Send();

        Assert.Equal("Jogo de Exemplo", name);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_game, "PS3_GAME", "USRDIR", "EBOOT.BIN")), _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/USRDIR/EBOOT.BIN"]);
        Assert.Contains(120L, _ftp.AppendOffsets);
        Assert.Equal(3, _ftp.AppendOffsets.Count);   // the complete card was not sent again
    }

    [Fact]
    public async Task FileOnThePs3BiggerThanTheLocalOne_Fails_InsteadOfInventingAnotherName()
    {
        _ours.Add("/dev_hdd0/GAMES/Jogo de Exemplo");
        _ftp.Files["/dev_hdd0/GAMES/Jogo de Exemplo/PS3_GAME/PARAM.SFO"] = new byte[99];

        await Assert.ThrowsAsync<TransferIncompleteException>(() => Send());
        Assert.DoesNotContain(_ftp.Files.Keys, k => k.Contains("(2)"));
    }

    [Fact]
    public async Task APlainFile_GoesToTheFileSender()
    {
        var files = new NoFiles();
        var file = Path.Combine(_game, "PS3_DISC.SFB");
        await Sender(files).SendAsync(file, "/dev_hdd0/PS3ISO/", new Sink(_progress), CancellationToken.None);
        Assert.Equal(file, files.Got);
        Assert.Empty(_ftp.Files);
    }
}
