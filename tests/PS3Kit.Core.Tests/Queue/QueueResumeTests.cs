using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Queue;

/// <summary>Fechar o programa no meio da fila e continuar depois: diário, conferência com o console e retomada.</summary>
public sealed class QueueResumeTests : IDisposable
{
    private const long OneGb = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-r-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();
    private readonly FakeWebMan _web;
    private readonly FakeSender _sender;
    private readonly SentRegistry _reg;
    private readonly QueueJournal _journal;
    private readonly InstallQueue _q;
    private readonly List<(string File, PartState State)> _events = new();
    private readonly List<(string File, JournalPhase Phase)> _phases = new();

    public QueueResumeTests()
    {
        _web = new FakeWebMan(_clock);
        _sender = new FakeSender(_web);
        _reg = new SentRegistry(Path.Combine(_dir, "enviados.json"));
        _journal = new QueueJournal(Path.Combine(_dir, "fila.json"));
        _q = new InstallQueue(_web, _sender, _reg, _clock, _journal);
        _q.PartChanged += (i, s, _) =>
        {
            _events.Add((Path.GetFileName(i.LocalPath), s));
            // O que o diário dizia no instante de cada mudança: é o que sobraria se o programa fechasse ali.
            foreach (var e in _journal.Load()) _phases.Add((Path.GetFileName(e.LocalPath), e.Phase));
        };
    }

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static QueueItem Pkg(string game, int part, long size = OneGb) =>
        new($@"C:\x\{part} - {game}.pkg", ItemKind.Package, game, game, part, size, ItemClassifier.PackageDir);

    private static QueueItem Theme(string name) =>
        new($@"C:\x\{name}.p3t", ItemKind.Theme, name, name, 1, 1000, ItemClassifier.ThemeDir);

    private static JournalEntry Entry(QueueItem i, JournalPhase phase, string? name = null) =>
        new(i.LocalPath, i.Kind, i.GameKey, i.Title, i.Part, i.SizeBytes, i.RemoteDir, phase, name);

    private PartState Last(string file) => _events.Last(e => e.File == file).State;

    // ---- diário durante a fila ----

    [Fact]
    public async Task Run_ToTheEnd_LeavesNoJournal()
    {
        await _q.RunAsync(new[] { Pkg("A", 1), Pkg("A", 2) }, default);
        Assert.False(File.Exists(Path.Combine(_dir, "fila.json")));
    }

    [Fact]
    public async Task Run_JournalFollowsEachPhase()
    {
        await _q.RunAsync(new[] { Pkg("A", 1) }, default);
        Assert.Contains(("1 - A.pkg", JournalPhase.Sending), _phases);
        Assert.Contains(("1 - A.pkg", JournalPhase.Sent), _phases);   // no instante em que a tela passa a "instalando"
        Assert.Contains(("1 - A.pkg", JournalPhase.Done), _phases);
    }

    [Fact]
    public async Task Cancelled_WhileInstalling_JournalSaysInstallRequested_WithRemoteName()
    {
        using var cts = new CancellationTokenSource();
        _web.InstallDuration = _ => TimeSpan.FromMinutes(10);
        _q.PartChanged += (i, s, _) => { if (s == PartState.Installing && i.Part == 2) _web.OnVerifyProbe = null; };
        _web.Reachable = now => { if (_sender.Sent.Count == 2 && _web.Installs.Count == 2) cts.Cancel(); return true; };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _q.RunAsync(new[] { Pkg("A", 1), Pkg("A", 2), Pkg("A", 3) }, cts.Token));

        var saved = new QueueJournal(Path.Combine(_dir, "fila.json")).Load();
        Assert.Equal([JournalPhase.Done, JournalPhase.InstallRequested, JournalPhase.Waiting], saved.Select(e => e.Phase));
        Assert.Equal("2 - A.pkg", saved[1].RemoteName);
    }

    // ---- conferência com o console ----

    [Fact]
    public async Task Plan_FinalPartsDoNotComeBack_WaitingAndSendingAreSent()
    {
        var plan = await QueueReconciler.PlanAsync(
        [
            Entry(Pkg("A", 1), JournalPhase.Done, "1 - A.pkg"),
            Entry(Pkg("B", 1), JournalPhase.Failed),
            Entry(Pkg("C", 1), JournalPhase.Sending, "1 - C.pkg"),
            Entry(Pkg("C", 2), JournalPhase.Waiting),
        ], _web, default);

        Assert.Equal([new QueueWork(Pkg("C", 1)), new QueueWork(Pkg("C", 2))], plan);
    }

    [Fact]
    public async Task Plan_InstallRequested_PkgGone_IsInstalled()
    {
        var plan = await QueueReconciler.PlanAsync([Entry(Pkg("A", 1), JournalPhase.InstallRequested, "1 - A.pkg")], _web, default);
        Assert.Empty(plan);
    }

    [Fact]
    public async Task Plan_InstallRequested_PkgStillThere_WatchesFirst()
    {
        _web.Packages.Add("1 - A.pkg");
        var plan = await QueueReconciler.PlanAsync([Entry(Pkg("A", 1), JournalPhase.InstallRequested, "1 - A.pkg")], _web, default);
        Assert.Equal(new QueueWork(Pkg("A", 1), ResumeStep.WatchInstall, "1 - A.pkg"), Assert.Single(plan));
    }

    [Fact]
    public async Task Plan_Sent_PkgThere_Installs_PkgGone_SendsAgain()
    {
        _web.Packages.Add("1 - A.pkg");
        var plan = await QueueReconciler.PlanAsync(
            [Entry(Pkg("A", 1), JournalPhase.Sent, "1 - A.pkg"), Entry(Pkg("B", 1), JournalPhase.Sent, "1 - B.pkg")], _web, default);

        Assert.Equal([new QueueWork(Pkg("A", 1), ResumeStep.Install, "1 - A.pkg"), new QueueWork(Pkg("B", 1))], plan);
    }

    [Fact]
    public async Task Plan_SentTheme_IsDone()
    {
        var plan = await QueueReconciler.PlanAsync([Entry(Theme("T"), JournalPhase.Sent, "T.p3t")], _web, default);
        Assert.Empty(plan);
    }

    [Fact]
    public async Task Plan_Ps3Silent_Throws_InsteadOfGuessing()
    {
        _web.Reachable = _ => false;
        await Assert.ThrowsAsync<WebManUnreachableException>(() =>
            QueueReconciler.PlanAsync([Entry(Pkg("A", 1), JournalPhase.InstallRequested, "1 - A.pkg")], _web, default));
    }

    // ---- retomada ----

    [Fact]
    public async Task Resume_Install_DoesNotSendAgain()
    {
        _web.Packages.Add("1 - A.pkg");
        await _q.RunAsync(new[] { new QueueWork(Pkg("A", 1), ResumeStep.Install, "1 - A.pkg") }, default);

        Assert.Empty(_sender.Sent);
        Assert.Equal(ItemClassifier.PackageDir + "1 - A.pkg", Assert.Single(_web.Installs));
        Assert.Equal(PartState.Done, Last("1 - A.pkg"));
        Assert.DoesNotContain(_events, e => e.State == PartState.Sending);
    }

    [Fact]
    public async Task Resume_Watch_Ps3StillInstalling_NeverAsksAgain()
    {
        // O programa fechou com a instalação pedida; o PS3 continua instalando e termina 3 minutos depois de reaberto.
        _web.Packages.Add("1 - A.pkg");
        var t0 = _clock.Now;
        _web.FreeGbAt = now => 200 - Math.Min(180, (now - t0).TotalSeconds) / 100;   // o espaço livre vai caindo
        _web.VanishAt["1 - A.pkg"] = t0 + TimeSpan.FromMinutes(3);

        await _q.RunAsync(new[] { new QueueWork(Pkg("A", 1), ResumeStep.WatchInstall, "1 - A.pkg") }, default);

        Assert.Empty(_web.Installs);
        Assert.Empty(_sender.Sent);
        Assert.Equal(PartState.Done, Last("1 - A.pkg"));
    }

    [Fact]
    public async Task Resume_Watch_Ps3Idle_AsksAgainAfterFiveQuietMinutes()
    {
        // O PS3 foi desligado e religado: o pacote está lá e nada acontece.
        _web.Packages.Add("1 - A.pkg");
        var t0 = _clock.Now;

        await _q.RunAsync(new[] { new QueueWork(Pkg("A", 1), ResumeStep.WatchInstall, "1 - A.pkg") }, default);

        Assert.Single(_web.Installs);
        Assert.True(_web.InstallTimes[0] - t0 >= InstallMonitor.ResumeQuiet);
        Assert.Equal(PartState.Done, Last("1 - A.pkg"));
    }

    [Fact]
    public async Task Resume_Watch_Ps3Offline_DoesNotCountAsQuiet()
    {
        _web.Packages.Add("1 - A.pkg");
        var t0 = _clock.Now;
        _web.Reachable = now => now - t0 > TimeSpan.FromMinutes(20);   // 20 minutos sem resposta

        await _q.RunAsync(new[] { new QueueWork(Pkg("A", 1), ResumeStep.WatchInstall, "1 - A.pkg") }, default);

        Assert.True(_web.InstallTimes[0] - t0 >= TimeSpan.FromMinutes(20) + InstallMonitor.ResumeQuiet);
    }

    [Fact]
    public async Task ClosedMidQueue_ThenReopened_FinishesWithoutRedoingWhatWasDone()
    {
        // Primeira sessão: fecha (cancela) com a parte 2 instalando.
        using var cts = new CancellationTokenSource();
        _web.InstallDuration = _ => TimeSpan.FromMinutes(10);
        _web.Reachable = _ => { if (_web.Installs.Count == 2) cts.Cancel(); return true; };
        var items = new[] { Pkg("A", 1), Pkg("A", 2), Pkg("A", 3) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _q.RunAsync(items, cts.Token));
        _web.Reachable = _ => true;
        var t0 = _clock.Now;
        // O PS3 segue instalando a parte 2 por mais 10 minutos: o espaço livre cai, depois para.
        _web.FreeGbAt = now => 200 - Math.Min(10, (now - t0).TotalMinutes) * 0.3;

        // Segunda sessão: outro objeto de fila, o mesmo diário em disco.
        var journal = new QueueJournal(Path.Combine(_dir, "fila.json"));
        var plan = await QueueReconciler.PlanAsync(journal.Load(), _web, default);
        Assert.Equal([ResumeStep.WatchInstall, ResumeStep.Send], plan.Select(w => w.Step));

        var again = new InstallQueue(_web, _sender, _reg, _clock, journal);
        var states = new Dictionary<string, PartState>();
        again.PartChanged += (i, s, _) => states[Path.GetFileName(i.LocalPath)] = s;
        var skipped = await again.RunAsync(plan, default);

        Assert.Empty(skipped);
        Assert.Equal(PartState.Done, states["2 - A.pkg"]);
        Assert.Equal(PartState.Done, states["3 - A.pkg"]);
        Assert.Equal(["1 - A.pkg", "2 - A.pkg", "3 - A.pkg"], _sender.Sent);          // nenhuma parte enviada duas vezes
        Assert.Equal(3, _web.Installs.Count);                                          // nenhuma instalação pedida duas vezes
        Assert.False(File.Exists(Path.Combine(_dir, "fila.json")));
    }
}
