using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Queue;

/// <summary>Resultado do acompanhamento de uma instalação.</summary>
/// <param name="Done">true = terminou; false = parada (pular o jogo).</param>
/// <param name="PkgVanished">O PS3 apagou o PKG de packages/.</param>
/// <param name="StalledFor">Tempo sem progresso, contado só com o PS3 respondendo.</param>
public sealed record MonitorOutcome(bool Done, bool PkgVanished, TimeSpan StalledFor);

/// <summary>
/// Acompanha a instalação de um PKG pelo webMAN. Progresso = mudança no espaço livre (≥ 0,05 GB),
/// na lista de packages/ ou na pasta do jogo. Fim = PKG sumiu e nada mudou por 60 s (15 s se a
/// parte é pequena), ou parte pequena parada 60 s — mas nunca enquanto o console disser "Installing". Sem progresso por 15 min → verificação ativa.
/// PS3 sem resposta nunca conta para o pulo.
/// </summary>
public sealed class InstallMonitor
{
    public static readonly TimeSpan PollLarge = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan PollSmall = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan QuietDone = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan QuietDoneSmall = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan StallLimit = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan VerifyGap = TimeSpan.FromSeconds(30);
    public const int VerifyTries = 3;
    public const long SmallBytes = (long)(0.3 * 1024 * 1024 * 1024);
    public const double FreeDeltaGb = 0.05;
    /// <summary>Ao retomar: tempo parado, com o pacote ainda lá, que prova que o PS3 não está instalando.</summary>
    public static readonly TimeSpan ResumeQuiet = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ResumeQuietSmall = TimeSpan.FromSeconds(60);
    public static string NoAnswerNotice => Say.In("PS3 sem resposta, tentando reconectar…", "The PS3 is not answering, trying to reconnect…", "La PS3 no responde, intentando reconectar…");
    /// <summary>Troca o aviso anterior quando o PS3 volta: visto no console, o "sem resposta" ficava na tela até o fim.</summary>
    public static string AnswerBackNotice => Say.In("O PS3 voltou a responder.", "The PS3 is answering again.", "La PS3 volvió a responder.");

    private readonly IWebMan _web;
    private readonly IClock _clock;
    private readonly Action<string> _notice;

    public InstallMonitor(IWebMan web, IClock clock, Action<string> notice)
    {
        _web = web;
        _clock = clock;
        _notice = notice;
    }

    private sealed record Snapshot(double? FreeGb, IReadOnlyList<RemoteEntry> Packages, (int Count, long Bytes)? Game, bool Installing = false)
    {
        public bool HasPkg(string name) => Packages.Any(e => !e.IsFolder && string.Equals(e.Name, name, StringComparison.Ordinal));

        public bool DiffersFrom(Snapshot o)
        {
            if (FreeGb.HasValue != o.FreeGb.HasValue) return true;
            if (FreeGb.HasValue && Math.Abs(FreeGb.Value - o.FreeGb!.Value) >= FreeDeltaGb) return true;
            if (!Game.Equals(o.Game)) return true;
            var a = Packages.Select(e => (e.Name, e.SizeBytes)).OrderBy(x => x.Name, StringComparer.Ordinal);
            var b = o.Packages.Select(e => (e.Name, e.SizeBytes)).OrderBy(x => x.Name, StringComparer.Ordinal);
            return !a.SequenceEqual(b);
        }
    }

    /// <param name="packagesDir">Pasta do PKG no PS3 (ex. /dev_hdd0/packages/).</param>
    /// <param name="pkgName">Nome final do PKG no PS3.</param>
    /// <param name="gameDir">/dev_hdd0/game/&lt;TitleId&gt;, ou null se desconhecido.</param>
    public async Task<MonitorOutcome> WatchAsync(string packagesDir, string pkgName, long sizeBytes, string? gameDir, CancellationToken ct)
    {
        var small = sizeBytes < SmallBytes;
        var poll = small ? PollSmall : PollLarge;
        var quietDone = small ? QuietDoneSmall : QuietDone;
        var outage = false;

        Snapshot? last = null;
        while (last == null)
        {
            last = await TakeAsync(packagesDir, gameDir, ct);
            if (last == null) { NoteOutage(ref outage); await _clock.Delay(poll, ct); }
        }
        EndOutage(ref outage);

        var quiet = TimeSpan.Zero;    // sem mudança, com o PS3 respondendo
        var sawInstalling = last.Installing;
        while (true)
        {
            await _clock.Delay(poll, ct);
            var now = await TakeAsync(packagesDir, gameDir, ct);
            if (now == null) { NoteOutage(ref outage); continue; }   // não conta tempo
            EndOutage(ref outage);

            if (now.DiffersFrom(last)) { quiet = TimeSpan.Zero; last = now; }
            else quiet += poll;

            var gone = !last.HasPkg(pkgName);
            if (gone && quiet >= quietDone) return new MonitorOutcome(true, true, TimeSpan.Zero);
            // O próprio console diz quando está instalando: parte pequena não é dada por terminada no meio,
            // e termina assim que ele para de dizer (em vez de esperar o silêncio).
            if (small && now.Installing && quiet < StallLimit) { sawInstalling = true; continue; }
            if (small && sawInstalling && !now.Installing) return new MonitorOutcome(true, false, TimeSpan.Zero);
            if (small && !now.Installing && quiet >= QuietDone) return new MonitorOutcome(true, false, TimeSpan.Zero);

            if (quiet >= StallLimit)
            {
                // Verificação ativa: o PS3 responde e confirma que nada mudou?
                Snapshot? check = null;
                for (var i = 0; i < VerifyTries && check == null; i++)
                {
                    if (i > 0) await _clock.Delay(VerifyGap, ct);
                    if (await ProbeOrNullAsync(ct) != null) check = await TakeAsync(packagesDir, gameDir, ct);
                }
                if (check == null) { NoteOutage(ref outage); continue; }   // volta a esperar, sem pular
                EndOutage(ref outage);
                if (check.DiffersFrom(last)) { quiet = TimeSpan.Zero; last = check; continue; }
                if (!check.HasPkg(pkgName)) return new MonitorOutcome(true, true, TimeSpan.Zero);
                return new MonitorOutcome(false, false, quiet);
            }
        }
    }

    /// <summary>
    /// Retomada: observa, sem pedir nada, um pacote cuja instalação já tinha sido pedida antes de o programa fechar.
    /// true = o pacote sumiu (o PS3 terminou de instalar). false = o pacote continua lá e nada mudou por
    /// <see cref="ResumeQuiet"/> (<see cref="ResumeQuietSmall"/> se pequeno): o PS3 não está instalando, é preciso pedir de novo.
    /// PS3 sem resposta não conta tempo.
    /// </summary>
    public async Task<bool> WatchResumedAsync(string packagesDir, string pkgName, long sizeBytes, string? gameDir, CancellationToken ct)
    {
        var small = sizeBytes < SmallBytes;
        var poll = small ? PollSmall : PollLarge;
        var quietDone = small ? QuietDoneSmall : QuietDone;
        var quietIdle = small ? ResumeQuietSmall : ResumeQuiet;
        var outage = false;

        Snapshot? last = null;
        while (last == null)
        {
            last = await TakeAsync(packagesDir, gameDir, ct);
            if (last == null) { NoteOutage(ref outage); await _clock.Delay(poll, ct); }
        }
        EndOutage(ref outage);

        var quiet = TimeSpan.Zero;
        while (true)
        {
            await _clock.Delay(poll, ct);
            var now = await TakeAsync(packagesDir, gameDir, ct);
            if (now == null) { NoteOutage(ref outage); continue; }
            EndOutage(ref outage);

            if (now.DiffersFrom(last)) { quiet = TimeSpan.Zero; last = now; }
            else quiet += poll;

            var gone = !last.HasPkg(pkgName);
            if (gone && quiet >= quietDone) return true;
            if (!gone && quiet >= quietIdle) return false;
        }
    }

    private void EndOutage(ref bool outage)
    {
        if (!outage) return;
        outage = false;
        _notice(AnswerBackNotice);
    }

    private void NoteOutage(ref bool outage)
    {
        if (outage) return;
        outage = true;
        _notice(NoAnswerNotice);
    }

    /// <summary>Lê os sinais; null se o PS3 não respondeu.</summary>
    private async Task<Snapshot?> TakeAsync(string packagesDir, string? gameDir, CancellationToken ct)
    {
        try
        {
            var info = await _web.ProbeAsync(ct);
            if (info == null) return null;
            var pkgs = await _web.ListAsync(packagesDir, ct);
            (int, long)? game = null;
            if (gameDir != null)
            {
                try
                {
                    var g = await _web.ListAsync(gameDir, ct);
                    game = (g.Count, g.Sum(e => e.SizeBytes ?? 0));
                }
                catch (Exception e) when (e is not OperationCanceledException) { game = null; }
            }
            return new Snapshot(info.FreeGb, pkgs, game, info.IsInstalling);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;   // qualquer erro de leitura = sem resposta (pausa o relógio, nunca pula)
        }
    }

    private async Task<WebManInfo?> ProbeOrNullAsync(CancellationToken ct)
    {
        try { return await _web.ProbeAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }
}
