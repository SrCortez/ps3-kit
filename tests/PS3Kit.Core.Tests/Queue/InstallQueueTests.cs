using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Queue;

public sealed class FakeClock : IClock
{
    public DateTimeOffset Now { get; private set; } = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
    public Task Delay(TimeSpan delay, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Now += delay; return Task.CompletedTask; }
}

/// <summary>PS3 de mentira: packages/ guarda o que foi enviado; cada PKG some após InstallDuration (null = nunca).</summary>
public sealed class FakeWebMan : IWebMan
{
    private readonly FakeClock _clock;
    public FakeWebMan(FakeClock clock) { _clock = clock; }

    public double FreeGb = 200;
    /// <summary>Espaço livre em função da hora (retomada: o PS3 instalando sozinho); null = <see cref="FreeGb"/>.</summary>
    public Func<DateTimeOffset, double>? FreeGbAt;
    /// <summary>O que a linha "Status" da página diz em cada hora; null = nada.</summary>
    public Func<DateTimeOffset, string?>? ActivityAt;
    /// <summary>Pacotes que somem numa hora marcada, sem pedido de instalação (instalação que já corria antes).</summary>
    public readonly Dictionary<string, DateTimeOffset> VanishAt = new();
    public readonly List<DateTimeOffset> InstallTimes = new();
    public readonly HashSet<string> Packages = new(StringComparer.Ordinal);
    public Func<string, TimeSpan?> InstallDuration = _ => TimeSpan.FromMinutes(2);
    public Func<DateTimeOffset, bool> Reachable = _ => true;
    public Action<FakeWebMan>? OnVerifyProbe;
    public Func<string, DateTimeOffset, IReadOnlyList<RemoteEntry>?> GameDir = (_, _) => null;
    public Func<DateTimeOffset, Exception?> ListThrows = _ => null;
    public readonly List<string> Installs = new();
    /// <summary>Erro do /install.ps3 com o PS3 respondendo (webMAN recusou).</summary>
    public Func<DateTimeOffset, Exception?> InstallThrows = _ => null;
    public readonly List<string> Deletes = new();
    public int Refreshes;
    private readonly Dictionary<string, DateTimeOffset> _started = new();
    private DateTimeOffset? _lastProbe;

    private void Tick()
    {
        foreach (var (path, t) in _started.ToList())
        {
            var d = InstallDuration(path);
            if (d != null && _clock.Now - t >= d) { Packages.Remove(Path.GetFileName(path)); _started.Remove(path); }
        }
        foreach (var (name, at) in VanishAt.ToList())
            if (_clock.Now >= at) { Packages.Remove(name); VanishAt.Remove(name); }
    }

    public Task<WebManInfo?> ProbeAsync(CancellationToken ct)
    {
        Tick();
        if (!Reachable(_clock.Now)) return Task.FromResult<WebManInfo?>(null);
        if (_lastProbe == _clock.Now) OnVerifyProbe?.Invoke(this);   // 2ª leitura no mesmo instante = verificação ativa
        _lastProbe = _clock.Now;
        return Task.FromResult<WebManInfo?>(new WebManInfo("1.47", "4.92", FreeGbAt?.Invoke(_clock.Now) ?? FreeGb, Activity: ActivityAt?.Invoke(_clock.Now)));
    }

    public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct)
    {
        if (!Reachable(_clock.Now)) throw new WebManUnreachableException("off");
        if (ListThrows(_clock.Now) is { } ex) throw ex;
        if (dir != ItemClassifier.PackageDir)
            return GameDir(dir, _clock.Now) is { } g ? Task.FromResult(g) : throw new WebManUnreachableException("404");
        return Task.FromResult<IReadOnlyList<RemoteEntry>>(Packages.Select(n => new RemoteEntry(n, 1, false)).ToList());
    }

    public Task InstallAsync(string remotePath, CancellationToken ct)
    {
        if (!Reachable(_clock.Now)) throw new WebManUnreachableException("off");
        if (InstallThrows(_clock.Now) is { } ex) throw ex;
        Installs.Add(remotePath);
        InstallTimes.Add(_clock.Now);
        _started[remotePath] = _clock.Now;
        return Task.CompletedTask;
    }

    public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => throw new NotSupportedException();
    public readonly List<string> Gets = new();
    public Func<string, string> GetAnswer = _ => "";
    public Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        if (!Reachable(_clock.Now)) throw new WebManUnreachableException("off");
        Gets.Add(pathAndQuery);
        return Task.FromResult(GetAnswer(pathAndQuery));
    }
    public Task RefreshAsync(CancellationToken ct) { Refreshes++; return Task.CompletedTask; }
    public Task DeleteAsync(string remotePath, CancellationToken ct) { Deletes.Add(remotePath); return Task.CompletedTask; }
}

public sealed class FakeSender : ISender
{
    private readonly FakeWebMan _web;
    public FakeSender(FakeWebMan web) { _web = web; }
    public readonly List<string> Sent = new();
    /// <summary>Snapshot de packages/ no instante de cada envio.</summary>
    public readonly List<string[]> PackagesAtSend = new();
    public Func<string, Exception?> Throws = _ => null;

    public Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
    {
        var name = Path.GetFileName(localPath);
        if (Throws(name) is { } ex) throw ex;
        p.Report(new SendProgress(50, 100, 10));
        p.Report(new SendProgress(100, 100, 10));
        PackagesAtSend.Add(_web.Packages.ToArray());
        Sent.Add(name);
        if (remoteDir == ItemClassifier.PackageDir) _web.Packages.Add(name);
        return Task.FromResult(name);
    }
}

public sealed class InstallQueueTests : IDisposable
{
    private const long OneGb = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-q-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly FakeWebMan _web;
    private readonly FakeSender _sender;
    private readonly SentRegistry _reg;
    private readonly InstallQueue _q;
    private readonly Dictionary<string, PartState> _states = new();
    private readonly List<string> _notices = new();

    public InstallQueueTests()
    {
        _web = new FakeWebMan(_clock);
        _sender = new FakeSender(_web);
        _reg = new SentRegistry(Path.Combine(_dir, "enviados.json"));
        _q = new InstallQueue(_web, _sender, _reg, _clock);
        _q.PartChanged += (i, s, _) => _states[Path.GetFileName(i.LocalPath)] = s;
        _q.Notice += _notices.Add;
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static QueueItem Pkg(string game, int part, long size = OneGb) =>
        new($@"C:\x\{part} - {game}.pkg", ItemKind.Package, game, game, part, size, ItemClassifier.PackageDir);

    [Fact]
    public async Task Run_InstallsPartsInOrder_OnePerTime()
    {
        var items = new[] { Pkg("A", 1), Pkg("A", 2), Pkg("B", 1) };
        var skipped = await _q.RunAsync(items, default);

        Assert.Empty(skipped);
        Assert.Equal(new[] { "1 - A.pkg", "2 - A.pkg", "1 - B.pkg" }, _sender.Sent);
        Assert.Equal(3, _web.Installs.Count);
        Assert.All(_sender.PackagesAtSend, p => Assert.Empty(p));   // a anterior já tinha terminado
        Assert.All(_states.Values, s => Assert.Equal(PartState.Done, s));
        Assert.Equal(1, _web.Refreshes);
    }

    [Fact]
    public async Task Run_DoneWhenPkgVanishes_EvenIfFreeSpaceFlat()
    {
        var start = _clock.Now;
        var skipped = await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.False(_reg.IsOurs(ItemClassifier.PackageDir + "1 - A.pkg"));   // o PS3 apagou: sai do registro
        Assert.Empty(_web.Deletes);
        Assert.True(_clock.Now - start < TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Run_Stall15Min_SkipsWholeGame_ContinuesOthers()
    {
        _web.InstallDuration = p => p.Contains(" A.pkg") ? null : TimeSpan.FromMinutes(2);
        var skipped = await _q.RunAsync(new[] { Pkg("A", 1), Pkg("A", 2), Pkg("B", 1) }, default);

        var s = Assert.Single(skipped);
        Assert.Equal("A", s.GameKey);
        Assert.True(s.StalledFor >= TimeSpan.FromMinutes(15));
        Assert.Equal(PartState.Skipped, _states["1 - A.pkg"]);
        Assert.Equal(PartState.Skipped, _states["2 - A.pkg"]);
        Assert.Equal(PartState.Done, _states["1 - B.pkg"]);
        Assert.DoesNotContain("2 - A.pkg", _sender.Sent);
        Assert.True(_reg.IsOurs(ItemClassifier.PackageDir + "1 - A.pkg"));
        Assert.Empty(_web.Deletes);
    }

    [Fact]
    public async Task Run_Unreachable_NeverSkips()
    {
        var t0 = _clock.Now;
        _web.InstallDuration = _ => TimeSpan.FromMinutes(42);
        _web.Reachable = now => now - t0 < TimeSpan.FromMinutes(1) || now - t0 >= TimeSpan.FromMinutes(41);

        var skipped = await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.Single(_notices, n => n == "PS3 sem resposta, tentando reconectar…");
        // Quando o PS3 volta, o aviso é trocado: visto no console, ele ficava na tela até o fim da instalação.
        Assert.True(_notices.LastIndexOf(InstallMonitor.AnswerBackNotice) > _notices.IndexOf(InstallMonitor.NoAnswerNotice));
    }

    [Fact]
    public async Task Run_ProgressDuringVerification_Continues()
    {
        _web.InstallDuration = _ => TimeSpan.FromMinutes(25);
        var changed = false;
        var t0 = _clock.Now;   // ignora a leitura dupla do início (checagem de espaço + 1º retrato)
        _web.OnVerifyProbe = w => { if (!changed && _clock.Now - t0 > TimeSpan.FromMinutes(10)) { w.FreeGb -= 1; changed = true; } };

        var skipped = await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.True(changed);
        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
    }

    [Fact]
    public async Task Run_NotEnoughSpace_FailsGame()
    {
        _web.FreeGb = 3;   // A precisa de 2×1 + 2 = 4 GB; B (0,1 GB) precisa de 2,2 GB
        _web.InstallDuration = _ => TimeSpan.FromSeconds(20);   // pacote pequeno: o PS3 instala e apaga em segundos
        var small = Pkg("B", 1, OneGb / 10);
        var skipped = await _q.RunAsync(new[] { Pkg("A", 1), Pkg("A", 2), small }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Failed, _states["1 - A.pkg"]);
        Assert.Equal(PartState.Failed, _states["2 - A.pkg"]);
        Assert.Equal(PartState.Done, _states["1 - B.pkg"]);
        Assert.Equal(new[] { "1 - B.pkg" }, _sender.Sent);
    }

    [Fact]
    public async Task Run_ThemeNotInstalledViaInstallPs3()
    {
        var theme = new QueueItem(@"C:\x\Tema.p3t", ItemKind.Theme, "Tema", "Tema", 1, 1000, ItemClassifier.ThemeDir);
        var skipped = await _q.RunAsync(new[] { theme }, default);

        Assert.Empty(skipped);
        Assert.Empty(_web.Installs);
        Assert.Equal(PartState.Done, _states["Tema.p3t"]);
        Assert.True(_reg.IsOurs(ItemClassifier.ThemeDir + "Tema.p3t"));
        Assert.Equal(1, _web.Refreshes);
    }

    [Fact]
    public async Task Run_SenderThrowsUnexpected_FailsGameAndContinues()
    {
        _sender.Throws = n => n == "1 - A.pkg" ? new InvalidOperationException("Já existe no PS3") : null;
        PartFailure? reason = null;
        _q.PartChanged += (i, s, r) => { if (i.GameKey == "A" && s == PartState.Failed) reason ??= r; };

        var skipped = await _q.RunAsync(new[] { Pkg("A", 1), Pkg("A", 2), Pkg("B", 1) }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Failed, _states["1 - A.pkg"]);
        Assert.Equal(PartState.Failed, _states["2 - A.pkg"]);
        Assert.Equal(PartState.Done, _states["1 - B.pkg"]);
        Assert.Equal(FailureKind.Unexpected, reason!.Kind);
        Assert.IsType<InvalidOperationException>(reason.Error);
        Assert.Equal(1, _web.Refreshes);
    }

    [Fact]
    public async Task Run_MonitorListThrowsUnexpected_TreatedAsNoAnswer()
    {
        var t0 = _clock.Now;
        _web.InstallDuration = _ => TimeSpan.FromMinutes(40);
        _web.ListThrows = now => now - t0 > TimeSpan.FromMinutes(1) && now - t0 < TimeSpan.FromMinutes(39)
            ? new FormatException("página estranha") : null;

        var skipped = await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.Contains("PS3 sem resposta, tentando reconectar…", _notices);
    }

    [Fact]
    public async Task Run_RaisesSendProgress()
    {
        var got = new List<long>();
        _q.SendProgressChanged += (i, p) => got.Add(p.Sent);
        await _q.RunAsync(new[] { Pkg("A", 1) }, default);
        Assert.Equal(new long[] { 50, 100 }, got);
    }

    [Fact]
    public async Task Run_GameFolderGrowing_CountsAsProgress()
    {
        Directory.CreateDirectory(_dir);
        var local = Path.Combine(_dir, "1 - G.pkg");
        var hdr = new byte[256];
        hdr[0] = 0x7F; hdr[1] = (byte)'P'; hdr[2] = (byte)'K'; hdr[3] = (byte)'G';
        System.Text.Encoding.ASCII.GetBytes("UP0001-BLUS12345_00-0000000000000000").CopyTo(hdr, 0x30);
        File.WriteAllBytes(local, hdr);
        var item = new QueueItem(local, ItemKind.Package, "G", "G", 1, OneGb, ItemClassifier.PackageDir);

        var t0 = _clock.Now;
        _web.InstallDuration = _ => TimeSpan.FromMinutes(30);   // espaço parado; só a pasta do jogo cresce
        _web.GameDir = (dir, now) => dir == "/dev_hdd0/game/BLUS12345"
            ? new[] { new RemoteEntry("USRDIR", null, true), new RemoteEntry("EBOOT.BIN", (long)Math.Min((now - t0).TotalSeconds, 1800), false) }
            : null;

        var skipped = await _q.RunAsync(new[] { item }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, _states["1 - G.pkg"]);
    }

    [Fact]
    public async Task Run_SmallPackage_GameFolderAppears_DeletesOurPkg()
    {
        var t0 = _clock.Now;
        _web.InstallDuration = _ => null;   // pacote pequeno: o PS3 não apaga
        _web.GameDir = (dir, now) => dir != InstallQueue.GameDirRoot ? null
            : now - t0 < TimeSpan.FromSeconds(10)
                ? new[] { new RemoteEntry("AAAA00001", null, true, new DateTime(2026, 1, 1)) }
                : new[] { new RemoteEntry("AAAA00001", null, true, new DateTime(2026, 1, 1)), new RemoteEntry("BBBB00002", null, true, new DateTime(2026, 12, 11)) };

        await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10) }, default);

        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.Equal(ItemClassifier.PackageDir + "1 - A.pkg", Assert.Single(_web.Deletes));
        Assert.False(_reg.IsOurs(ItemClassifier.PackageDir + "1 - A.pkg"));
    }

    [Fact]
    public async Task Run_SmallPackage_ExistingFolderGetsNewDate_DeletesOurPkg()
    {
        var t0 = _clock.Now;
        _web.InstallDuration = _ => null;
        _web.GameDir = (dir, now) => dir != InstallQueue.GameDirRoot ? null
            : new[] { new RemoteEntry("AAAA00001", null, true, now - t0 < TimeSpan.FromSeconds(10) ? new DateTime(2026, 1, 1) : new DateTime(2026, 12, 11)) };

        await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10) }, default);

        Assert.Single(_web.Deletes);
    }

    [Fact]
    public async Task Run_SmallPackage_ConsoleStillSaysInstalling_WaitsForItToFinish()
    {
        // Medido no console: um pacote de 1,7 MB leva cerca de 95 s, mais que os 60 s de silêncio.
        var t0 = _clock.Now;
        _web.InstallDuration = _ => null;
        _web.ActivityAt = now => now - t0 < TimeSpan.FromSeconds(95) ? "Installing PKG" : null;
        _web.GameDir = (dir, now) => dir != InstallQueue.GameDirRoot ? null
            : new[] { new RemoteEntry("AAAA00001", null, true, now - t0 < TimeSpan.FromSeconds(90) ? new DateTime(2026, 1, 1) : new DateTime(2026, 12, 11)) };

        await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10) }, default);

        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.True(_clock.Now - t0 < TimeSpan.FromSeconds(120));   // termina quando o console para de dizer, sem esperar mais
    }

    [Fact]
    public async Task Run_SmallPackage_NothingChanged_KeepsPkgAndRegistry()
    {
        _web.InstallDuration = _ => null;
        _web.GameDir = (dir, _) => dir != InstallQueue.GameDirRoot ? null : new[] { new RemoteEntry("AAAA00001", null, true, new DateTime(2026, 1, 1)) };

        await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10) }, default);

        Assert.Empty(_web.Deletes);
        Assert.True(_reg.IsOurs(ItemClassifier.PackageDir + "1 - A.pkg"));
        Assert.Equal(PartState.Unconfirmed, _states["1 - A.pkg"]);   // sem prova, o resultado não diz "instalado"
    }

    [Fact]
    public async Task Run_UnconfirmedPart_DoesNotStopTheRestOfTheGame()
    {
        _web.InstallDuration = p => p.EndsWith("1 - A.pkg") ? null : TimeSpan.FromMinutes(2);

        var skipped = await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10), Pkg("A", 2) }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Unconfirmed, _states["1 - A.pkg"]);
        Assert.Equal(PartState.Done, _states["2 - A.pkg"]);
    }

    [Fact]
    public async Task Run_SmallPackage_GameListUnreadable_NeverDeletes()
    {
        _web.InstallDuration = _ => null;   // GameDir padrão devolve null: a leitura falha

        await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10) }, default);

        Assert.Empty(_web.Deletes);
        Assert.Equal(PartState.Unconfirmed, _states["1 - A.pkg"]);
    }

    [Fact]
    public async Task Run_LargePackage_NeverAsksToDelete()
    {
        _web.GameDir = (dir, now) => dir != InstallQueue.GameDirRoot ? null : new[] { new RemoteEntry("X", null, true, now.DateTime) };

        await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.Empty(_web.Deletes);
    }

    [Fact]
    public async Task Run_SmallPartInstallNeverAcknowledged_NotMarkedDone()
    {
        _web.InstallThrows = _ => new WebManUnreachableException("webMAN respondeu 500 em /install.ps3");
        var skipped = await _q.RunAsync(new[] { Pkg("A", 1, OneGb / 10) }, default);

        Assert.Empty(skipped);
        Assert.NotEqual(PartState.Done, _states["1 - A.pkg"]);
        Assert.Equal(PartState.Failed, _states["1 - A.pkg"]);
        Assert.Empty(_web.Installs);
    }

    [Fact]
    public async Task Run_InstallRefused_SaysInstallRefused_NotConnectionLost()
    {
        PartFailure? failure = null;
        _q.PartChanged += (_, _, f) => failure = f ?? failure;
        _web.InstallThrows = _ => new WebManUnreachableException("webMAN respondeu 400 em /install.ps3", statusCode: 400);
        await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Equal(FailureKind.InstallRefused, failure!.Kind);
    }

    [Fact]
    public async Task Run_SendRefusedByWebMan_SaysRefused()
    {
        PartFailure? failure = null;
        _q.PartChanged += (_, _, f) => failure = f ?? failure;
        _sender.Throws = _ => new WebManUnreachableException("webMAN respondeu 400 em /download.ps3", statusCode: 400);
        await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Equal(FailureKind.Refused, failure!.Kind);
    }

    [Fact]
    public async Task Run_InstallRequestFailsWhileUnreachable_RetriedAfterReconnect_NoSkip()
    {
        var t0 = _clock.Now;
        _web.Reachable = now => now - t0 >= TimeSpan.FromMinutes(20);   // cai logo antes do pedido de instalação

        var skipped = await _q.RunAsync(new[] { Pkg("A", 1) }, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, _states["1 - A.pkg"]);
        Assert.Equal(new[] { ItemClassifier.PackageDir + "1 - A.pkg" }, _web.Installs);
        Assert.Contains("PS3 sem resposta, tentando reconectar…", _notices);
    }

    [Fact]
    public async Task Run_InterruptedFtpSend_ResumesSameNameNextRun()
    {
        Directory.CreateDirectory(_dir);
        var data = Enumerable.Range(0, 100_000).Select(i => (byte)(i % 251)).ToArray();
        var local = Path.Combine(_dir, "1 - A.pkg");
        File.WriteAllBytes(local, data);
        var item = new QueueItem(local, ItemKind.Package, "A", "A", 1, data.Length, ItemClassifier.PackageDir);
        var remote = ItemClassifier.PackageDir + "1 - A.pkg";
        var ops = new PS3Kit.Core.Tests.Transfer.FtpSenderTests.FakeFtpOps { DropAlways = true };

        // 1ª execução: a rede cai de vez no meio do envio.
        var q1 = new InstallQueue(_web, new FtpSender(ops, _reg.IsOurs, [TimeSpan.Zero]), _reg, _clock);
        await q1.RunAsync(new[] { item }, default);
        Assert.True(ops.Files[remote].Length is > 0 and < 100_000);
        Assert.True(_reg.IsOurs(remote));   // o parcial é nosso

        // 2ª execução: retoma o mesmo arquivo, sem criar "1 - A (2).pkg".
        ops.DropAlways = false;
        ops.AppendOffsets.Clear();
        var resumedAt = ops.Files[remote].Length;
        var q2 = new InstallQueue(_web, new FtpSender(ops, _reg.IsOurs, [TimeSpan.Zero]), _reg, _clock);
        var states = new List<PartState>();
        q2.PartChanged += (_, s, _) => states.Add(s);
        await q2.RunAsync(new[] { item }, default);

        Assert.Equal(PartState.Done, states[^1]);
        Assert.Equal(data, ops.Files[remote]);
        Assert.Equal(new long[] { resumedAt }, ops.AppendOffsets);
        Assert.DoesNotContain(ops.Files.Keys, k => k.Contains("(2)"));
    }
}

public class PartFailureTests
{
    [Fact]
    public void KindOf_MapsKnownExceptions()
    {
        Assert.Equal(FailureKind.SendIncomplete, PartFailure.KindOf(new TransferIncompleteException("x")));
        Assert.Equal(FailureKind.Unreachable, PartFailure.KindOf(new IOException("Falha FTP")));
        Assert.Equal(FailureKind.Unreachable, PartFailure.KindOf(new WebManUnreachableException("x")));
        Assert.Equal(FailureKind.Unexpected, PartFailure.KindOf(new InvalidOperationException("x")));
        Assert.Equal(FailureKind.Refused, PartFailure.KindOf(new WebManUnreachableException("webMAN respondeu 400", statusCode: 400)));
        Assert.Equal(FailureKind.LocalPort, PartFailure.KindOf(new LocalPortException(8765, new System.Net.Sockets.SocketException(10013))));
    }
}
