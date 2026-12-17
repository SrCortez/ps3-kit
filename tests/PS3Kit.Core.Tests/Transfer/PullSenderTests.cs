using System.Net;
using System.Net.Sockets;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Transfer;

public sealed class PullSenderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _data = Enumerable.Range(0, 200_000).Select(i => (byte)(i % 251)).ToArray();
    private readonly string _local;

    public PullSenderTests()
    {
        Directory.CreateDirectory(_dir);
        _local = Path.Combine(_dir, "jogo.pkg");
        File.WriteAllBytes(_local, _data);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static LocalFileServer NewServer() => new(IPAddress.Loopback, FreePort());

    [Fact]
    public async Task Pull_ServesOnlyCurrentFile()
    {
        using var server = NewServer();
        var url = server.Serve(_local);
        using var http = new HttpClient();

        var ok = await http.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(_data, await ok.Content.ReadAsByteArrayAsync());

        var other = new Uri(url, "/outro/caminho.pkg");
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri(url, "/"))).StatusCode);
    }

    [Fact]
    public async Task Pull_ServerSupportsRange()
    {
        using var server = NewServer();
        var url = server.Serve(_local);
        using var http = new HttpClient();
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(150_000, null);
        var res = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal(_data[150_000..], await res.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Pull_Ps3DownloadsToItsTempFolderFirst_ProgressComesFromThere_AndItIsNotTakenForStalled()
    {
        using var server = NewServer();
        var ps3 = new FakePs3 { ViaTemp = true };
        // Sem olhar a pasta temporária, o destino fica em 0 o tempo todo e isto estouraria como "parou de baixar".
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(60));
        var reports = new List<SendProgress>();

        await sender.SendAsync(_local, "/dev_hdd0/packages", new SyncProgress(reports.Add), default);

        Assert.Equal(_data, ps3.Files["/dev_hdd0/packages/jogo.pkg"]);
        Assert.Contains(reports, r => r.Sent > 0 && r.Sent < r.Total);
    }

    [Fact]
    public async Task Pull_Ps3LeavesTheWholeFileInItsTempFolder_TheSenderMovesIt()
    {
        using var server = NewServer();
        var ps3 = new FakePs3 { ViaTemp = true, NeverMoves = true };
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));

        await sender.SendAsync(_local, "/dev_hdd0/packages", new SyncProgress(_ => { }), default);

        Assert.Equal(_data, ps3.Files["/dev_hdd0/packages/jogo.pkg"]);
        Assert.Equal([(PullSender.TempDir + "jogo.pkg", "/dev_hdd0/packages/jogo.pkg")], ps3.Renames);
        Assert.Equal(["/pad.ps3?circle", "/pad.ps3?off"], ps3.Gets);   // o aviso da TV é fechado, e o controle virtual, desligado
    }

    [Fact]
    public async Task Pull_CompletesWhenRemoteSizeMatches()
    {
        using var server = NewServer();
        var ps3 = new FakePs3();
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));
        var reports = new List<SendProgress>();

        var name = await sender.SendAsync(_local, "/dev_hdd0/packages", new SyncProgress(reports.Add), default);

        Assert.Equal("jogo.pkg", name);
        Assert.Equal("/dev_hdd0/packages", ps3.ToDir);
        Assert.Equal(_data, ps3.Files["/dev_hdd0/packages/jogo.pkg"]);
        Assert.Equal(new SendProgress(_data.Length, _data.Length, 0), reports[^1]);
    }

    [Fact]
    public async Task Pull_StalledRemote_ThrowsIncomplete()
    {
        using var server = NewServer();
        var ps3 = new FakePs3 { StallAt = 50_000 };
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAsync<TransferIncompleteException>(() =>
            sender.SendAsync(_local, "/p", new SyncProgress(_ => { }), default));
    }

    [Fact]
    public async Task Pull_ExistingForeignName_UsesFreeName()
    {
        using var server = NewServer();
        var ps3 = new FakePs3();
        var foreign = new byte[] { 1, 2, 3 };
        ps3.Files["/p/jogo.pkg"] = foreign;
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));

        var name = await sender.SendAsync(_local, "/p", new SyncProgress(_ => { }), default);

        Assert.Equal("jogo_2.pkg", name);
        Assert.Equal(foreign, ps3.Files["/p/jogo.pkg"]);
        Assert.Equal(_data, ps3.Files["/p/jogo_2.pkg"]);
    }

    [Fact]
    public async Task Pull_ServedNameIsSanitized()
    {
        var odd = Path.Combine(_dir, "Jogo é (2) & X.pkg");
        File.WriteAllBytes(odd, _data);
        using var server = NewServer();
        var ps3 = new FakePs3();
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));

        var name = await sender.SendAsync(odd, "/p", new SyncProgress(_ => { }), default);

        Assert.Equal("Jogo_e_2_X.pkg", name);
        Assert.Matches("^[A-Za-z0-9_.-]+$", name);
        Assert.Equal(_data, ps3.Files["/p/" + name]);
    }

    [Fact]
    public async Task Pull_OwnCompleteFile_ReturnsWithoutDownload()
    {
        using var server = NewServer();
        var ps3 = new FakePs3();
        ps3.Files["/p/jogo.pkg"] = _data.ToArray();
        var sender = new PullSender(ps3, ps3, server, p => p == "/p/jogo.pkg", TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(5));
        var reports = new List<SendProgress>();

        var name = await sender.SendAsync(_local, "/p", new SyncProgress(reports.Add), default);

        Assert.Equal("jogo.pkg", name);
        Assert.Null(ps3.ToDir);
        Assert.Equal(new SendProgress(_data.Length, _data.Length, 0), reports[^1]);
    }

    [Fact]
    public async Task Pull_SizeMatchWithoutServerHit_DoesNotComplete()
    {
        using var server = NewServer();
        var ps3 = new FakePs3 { NoFetch = true };
        // Aparece um arquivo do tamanho certo sem o PS3 ter puxado nada do servidor.
        ps3.Files["/p/jogo.pkg"] = _data.ToArray();
        ps3.HideUntilDownload = true;
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAsync<TransferIncompleteException>(() =>
            sender.SendAsync(_local, "/p", new SyncProgress(_ => { }), default));
    }

    [Fact]
    public async Task Pull_OwnPartial_DeletedAndRepulledSameName()
    {
        using var server = NewServer();
        var ps3 = new FakePs3();
        ps3.Files["/p/jogo.pkg"] = _data[..50_000];
        var chosen = new List<string>();
        var sender = new PullSender(ps3, ps3, server, p => p == "/p/jogo.pkg", TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));

        var name = await sender.SendAsync(_local, "/p", new SyncProgress(_ => { }), default, chosen.Add);

        Assert.Equal("jogo.pkg", name);
        Assert.Equal(new[] { "/p/jogo.pkg" }, ps3.Deletes);
        Assert.Equal(_data, ps3.Files["/p/jogo.pkg"]);
        Assert.False(ps3.Files.ContainsKey("/p/jogo_2.pkg"));
        Assert.Equal(new[] { "jogo.pkg" }, chosen);
    }

    [Fact]
    public async Task Pull_FtpQueryThatFailsOnTheWay_DoesNotLoseTheFile()
    {
        using var server = NewServer();
        var ps3 = new FakePs3 { SizeFailures = 3 };
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));

        await sender.SendAsync(_local, "/p", new SyncProgress(_ => { }), default);

        Assert.Equal(_data, ps3.Files["/p/jogo.pkg"]);
        Assert.Equal(0, ps3.SizeFailures);
    }

    [Fact]
    public async Task Pull_ForeignPartial_NotDeleted()
    {
        using var server = NewServer();
        var ps3 = new FakePs3();
        ps3.Files["/p/jogo.pkg"] = _data[..50_000];
        var sender = new PullSender(ps3, ps3, server, _ => false, TimeSpan.FromMilliseconds(5), TimeSpan.FromSeconds(30));

        var name = await sender.SendAsync(_local, "/p", new SyncProgress(_ => { }), default);

        Assert.Equal("jogo_2.pkg", name);
        Assert.Empty(ps3.Deletes);
        Assert.Equal(50_000, ps3.Files["/p/jogo.pkg"].Length);
    }

    [Fact]
    public async Task Server_ListensOnlyOnChosenLocalIp()
    {
        var port = FreePort();
        using var server = new LocalFileServer(IPAddress.Loopback, port);
        var url = server.Serve(_local);
        Assert.Equal(new[] { $"http://127.0.0.1:{port}/" }, server.ListeningPrefixes);   // nunca "http://+:porta/"
        using var http = new HttpClient();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(url)).StatusCode);
    }

    private sealed class SyncProgress(Action<SendProgress> a) : IProgress<SendProgress>
    {
        public void Report(SendProgress value) => a(value);
    }

    /// <summary>PS3 falso: ao receber /download.ps3 baixa a URL em segundo plano e cresce o arquivo remoto.</summary>
    private sealed class FakePs3 : IWebMan, IFtpOps
    {
        public Dictionary<string, byte[]> Files { get; } = new();
        public string? ToDir { get; private set; }
        public int? StallAt { get; init; }
        public bool NoFetch { get; init; }
        public bool HideUntilDownload { get; set; }
        /// <summary>Como o console de verdade: baixa para a pasta temporária e só no fim move para o destino.</summary>
        public bool ViaTemp { get; init; }
        /// <summary>Como o console com arquivo grande: baixa para a pasta temporária e deixa lá.</summary>
        public bool NeverMoves { get; init; }
        public readonly List<(string From, string To)> Renames = [];
        public Task RenameAsync(string from, string to)
        {
            lock (_gate) { Files[to] = Files[from]; Files.Remove(from); Renames.Add((from, to)); }
            return Task.CompletedTask;
        }
        private readonly object _gate = new();

        public async Task DownloadAsync(string toDir, Uri url, CancellationToken ct)
        {
            ToDir = toDir;
            HideUntilDownload = false;
            if (NoFetch) return;
            var name = Uri.UnescapeDataString(url.Segments[^1]);
            var path = toDir.TrimEnd('/') + "/" + name;
            _ = Task.Run(async () =>
            {
                using var http = new HttpClient();
                using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                await using var s = await res.Content.ReadAsStreamAsync();
                var buf = new byte[20_000];
                var acc = new List<byte>();
                int n;
                while ((n = await s.ReadAsync(buf)) > 0)
                {
                    acc.AddRange(buf.AsSpan(0, n).ToArray());
                    lock (_gate) Files[ViaTemp ? PullSender.TempDir + name : path] = acc.ToArray();
                    if (StallAt is { } cut && acc.Count >= cut) return;
                    await Task.Delay(2);
                }
                if (ViaTemp && !NeverMoves) lock (_gate) { Files[path] = Files[PullSender.TempDir + name]; Files.Remove(PullSender.TempDir + name); }
            });
            await Task.CompletedTask;
        }

        /// <summary>Consultas que falham, contadas a partir da segunda: a conexão FTP caiu enquanto o PS3 baixava.</summary>
        public int SizeFailures { get; set; }
        private int _sizeReads;

        public Task<long?> SizeAsync(string path)
        {
            if (++_sizeReads > 2 && SizeFailures > 0) { SizeFailures--; throw new IOException("Falha FTP"); }
            lock (_gate) return Task.FromResult(!HideUntilDownload && Files.TryGetValue(path, out var b) ? (long?)b.Length : null);
        }

        public Task<bool> ExistsAsync(string path) => Task.FromResult(Files.ContainsKey(path));
        public Task AppendFromAsync(Stream s, string path, long offset) => throw new NotSupportedException();
        public Task<WebManInfo?> ProbeAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) => throw new NotSupportedException();
        public Task InstallAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task RefreshAsync(CancellationToken ct) => throw new NotSupportedException();
        public List<string> Deletes { get; } = new();
        public readonly List<string> Gets = [];
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct) { lock (Gets) Gets.Add(pathAndQuery); return Task.FromResult(""); }

        public Task DeleteAsync(string remotePath, CancellationToken ct)
        {
            lock (_gate) { Deletes.Add(remotePath); Files.Remove(remotePath); }
            return Task.CompletedTask;
        }
    }
}
