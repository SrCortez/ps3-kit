using PS3Kit.Core.Transfer;

namespace PS3Kit.Core.Tests.Transfer;

public sealed class FtpSenderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _data = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251)).ToArray();
    private readonly string _local;

    public FtpSenderTests()
    {
        Directory.CreateDirectory(_dir);
        _local = Path.Combine(_dir, "jogo.pkg");
        File.WriteAllBytes(_local, _data);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static FtpSender Sender(FakeFtpOps ops, Func<string, bool>? isOurs = null) =>
        new(ops, isOurs ?? (_ => false), [TimeSpan.Zero]);

    [Fact]
    public async Task Send_NewFile_UploadsAndReturnsName()
    {
        var ops = new FakeFtpOps();
        var name = await Sender(ops).SendAsync(_local, "/dev_hdd0/packages/", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(_data, ops.Files["/dev_hdd0/packages/jogo.pkg"]);
        Assert.Equal(["/dev_hdd0/packages/"], ops.EnsuredDirs);   // the folder is made if the console does not have it
    }

    [Fact]
    public async Task Send_ExistingForeignFile_Renames()
    {
        var ops = new FakeFtpOps();
        ops.Files["/dev_hdd0/packages/jogo.pkg"] = new byte[10];
        ops.Files["/dev_hdd0/packages/jogo (2).pkg"] = new byte[10];
        var name = await Sender(ops).SendAsync(_local, "/dev_hdd0/packages", new Progress<SendProgress>(), default);
        Assert.Equal("jogo (3).pkg", name);
        Assert.Equal(_data, ops.Files["/dev_hdd0/packages/jogo (3).pkg"]);
        Assert.Equal(10, ops.Files["/dev_hdd0/packages/jogo.pkg"].Length);
    }

    [Fact]
    public async Task Send_PartialOwnFile_ResumesAtOffset()
    {
        var ops = new FakeFtpOps();
        ops.Files["/p/jogo.pkg"] = _data[..30_000];
        var name = await Sender(ops, p => p == "/p/jogo.pkg").SendAsync(_local, "/p", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(new long[] { 30_000 }, ops.AppendOffsets);
        Assert.Equal(_data, ops.Files["/p/jogo.pkg"]);
    }

    [Fact]
    public async Task Send_CompleteOwnFile_DoesNotResend()
    {
        var ops = new FakeFtpOps();
        ops.Files["/p/jogo.pkg"] = _data.ToArray();
        var name = await Sender(ops, _ => true).SendAsync(_local, "/p", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Empty(ops.AppendOffsets);
    }

    [Fact]
    public async Task Send_StaleConnectionAtStart_RetriesInsteadOfFailing()
    {
        // Visto no PS3 real: a conexão FTP fica parada durante a instalação da parte anterior (uns 15 min) e o PS3 a
        // encerra. A primeira consulta da parte seguinte falha; o envio tem de reconectar, não desistir do jogo.
        var ops = new FakeFtpOps { SizeFailuresLeft = 1 };
        var name = await Sender(ops).SendAsync(_local, "/p", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(_data, ops.Files["/p/jogo.pkg"]);
    }

    [Fact]
    public async Task Send_DropMidway_RetriesAndResumes()
    {
        var ops = new FakeFtpOps { DropOnceAfterBytes = 40_000 };
        var reports = new List<SendProgress>();
        var name = await Sender(ops).SendAsync(_local, "/p", new SyncProgress(reports.Add), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(_data, ops.Files["/p/jogo.pkg"]);
        Assert.Equal(2, ops.AppendOffsets.Count);
        Assert.Equal(0, ops.AppendOffsets[0]);
        Assert.Equal(40_000, ops.AppendOffsets[1]);
        Assert.Equal(_data.Length, reports[^1].Sent);
        Assert.Equal(_data.Length, reports[^1].Total);
        // A tela precisa saber que o envio está parado esperando o PS3, e que voltou a andar.
        var waiting = reports.FindIndex(r => r.Waiting);
        Assert.True(waiting >= 0);
        Assert.Equal(0, reports[waiting].BytesPerSecond);
        Assert.Contains(reports.Skip(waiting + 1), r => !r.Waiting && r.Sent > reports[waiting].Sent);
        Assert.False(reports[^1].Waiting);
    }

    [Fact]
    public async Task Send_LinkStillDownOnResumeQuery_KeepsRetrying()
    {
        var ops = new FakeFtpOps { DropOnceAfterBytes = 40_000, SizeFailuresAfterDrop = 2 };
        var name = await Sender(ops).SendAsync(_local, "/p", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(_data, ops.Files["/p/jogo.pkg"]);
        Assert.Equal(0, ops.SizeFailuresLeft);
    }

    [Fact]
    public async Task Send_AlwaysDropping_GivesUpAfterTheLastAttempt()
    {
        var ops = new FakeFtpOps { DropAlways = true };
        await Assert.ThrowsAsync<IOException>(() =>
            Sender(ops).SendAsync(_local, "/p", new Progress<SendProgress>(), default));
        Assert.Equal(FtpSender.MaxAttempts, ops.AppendOffsets.Count);
    }

    [Fact]
    public async Task Send_BytesOfTheOldConnectionArriveLate_TheResumeWaitsForThem()
    {
        // Visto no console: depois da queda, a conexão antiga ainda entrega ao PS3 o que tinha ficado na fila, bem
        // depois de a rede voltar. O envio só retoma quando o tamanho para de mudar, e parte do tamanho final.
        var ops = new FakeFtpOps { DropOnceAfterBytes = 40_000, LateBytes = 500, LateBytesAtSizeRead = 4, Source = _data };
        var name = await Sender(ops).SendAsync(_local, "/p", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(_data, ops.Files["/p/jogo.pkg"]);
        Assert.Equal([0, 40_500], ops.AppendOffsets);
    }

    [Fact]
    public async Task Send_Ps3DeletesThePartialFileAfterTheDrop_StartsAgainFromZero()
    {
        // Visto no console: uns 2 min depois da queda, a sessão antiga do PS3 desiste e apaga o arquivo parcial.
        var ops = new FakeFtpOps { DropOnceAfterBytes = 40_000, DeletedAtSizeRead = 5 };
        var name = await Sender(ops).SendAsync(_local, "/p", new Progress<SendProgress>(), default);
        Assert.Equal("jogo.pkg", name);
        Assert.Equal(_data, ops.Files["/p/jogo.pkg"]);
        Assert.Equal([0, 0], ops.AppendOffsets);
    }

    [Fact]
    public async Task Send_SizeMismatch_Throws()
    {
        var ops = new FakeFtpOps { TruncateTo = 99_000 };
        await Assert.ThrowsAsync<TransferIncompleteException>(() =>
            Sender(ops).SendAsync(_local, "/p", new Progress<SendProgress>(), default));
    }

    private sealed class SyncProgress(Action<SendProgress> a) : IProgress<SendProgress>
    {
        public void Report(SendProgress value) => a(value);
    }

    internal sealed class FakeFtpOps : IFtpOps
    {
        public Dictionary<string, byte[]> Files { get; } = new();
        public List<long> AppendOffsets { get; } = new();
        public long? DropOnceAfterBytes { get; set; }
        public bool DropAlways { get; set; }
        public long? TruncateTo { get; set; }
        public int SizeFailuresAfterDrop { get; set; }
        public int SizeFailuresLeft { get; set; }
        /// <summary>Bytes (a continuação certa do arquivo) que a conexão antiga entrega depois da queda, na enésima leitura de tamanho.</summary>
        public int LateBytes { get; set; }
        public int LateBytesAtSizeRead { get; set; }
        public byte[] Source { get; set; } = [];
        private int _sizeReadsAfterDrop = -1;
        /// <summary>A sessão antiga do PS3 apaga o parcial na enésima leitura de tamanho depois da queda.</summary>
        public int DeletedAtSizeRead { get; set; }

        public Task<long?> SizeAsync(string path)
        {
            if (SizeFailuresLeft > 0) { SizeFailuresLeft--; throw new IOException("link ainda fora"); }
            if (_sizeReadsAfterDrop >= 0) _sizeReadsAfterDrop++;
            if (LateBytes > 0 && _sizeReadsAfterDrop == LateBytesAtSizeRead && Files.TryGetValue(path, out var f))
            {
                Files[path] = [.. f, .. Source.AsSpan(f.Length, LateBytes)];
                LateBytes = 0;
            }
            if (DeletedAtSizeRead > 0 && _sizeReadsAfterDrop == DeletedAtSizeRead) { Files.Remove(path); DeletedAtSizeRead = 0; }
            return Task.FromResult(Files.TryGetValue(path, out var b) ? (long?)b.Length : null);
        }

        public Task<bool> ExistsAsync(string path) => Task.FromResult(Files.ContainsKey(path));

        public Task<bool> DirExistsAsync(string dir) => Task.FromResult(Files.Keys.Any(k => k.StartsWith(dir.TrimEnd('/') + "/", StringComparison.Ordinal)));

        public Task DeleteAsync(string path) { Files.Remove(path); return Task.CompletedTask; }

        public List<string> EnsuredDirs { get; } = new();
        public Task EnsureDirAsync(string dir) { EnsuredDirs.Add(dir); return Task.CompletedTask; }

        public async Task AppendFromAsync(Stream s, string path, long offset)
        {
            AppendOffsets.Add(offset);
            var current = Files.TryGetValue(path, out var b) ? b : [];
            Assert.Equal(offset, current.Length);
            var ms = new MemoryStream();
            ms.Write(current);
            var buf = new byte[8192];
            int n;
            while ((n = await s.ReadAsync(buf)) > 0)
            {
                if (DropOnceAfterBytes is { } cut && ms.Length + n >= cut)
                {
                    ms.Write(buf, 0, (int)(cut - ms.Length));
                    Files[path] = ms.ToArray();
                    DropOnceAfterBytes = null;
                    SizeFailuresLeft = SizeFailuresAfterDrop;
                    _sizeReadsAfterDrop = 0;
                    throw new IOException("conexão caiu");
                }
                ms.Write(buf, 0, n);
                Files[path] = ms.ToArray();
                if (DropAlways) throw new IOException("conexão caiu");
            }
            if (TruncateTo is { } t) Files[path] = ms.ToArray()[..(int)t];
            else Files[path] = ms.ToArray();

        }
    }
}
