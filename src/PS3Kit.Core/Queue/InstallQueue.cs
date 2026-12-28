using PS3Kit.Core.Items;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Queue;

/// <summary>Envia e instala as partes uma por vez, na ordem; jogo parado é pulado inteiro.</summary>
public sealed class InstallQueue
{
    public const double ReserveGb = 2.0;
    public const string GameDirRoot = "/dev_hdd0/game/";
    private const double Gb = 1024d * 1024 * 1024;

    private readonly IWebMan _web;
    private readonly ISender _sender;
    private readonly SentRegistry _reg;
    private readonly IClock _clock;
    private readonly QueueJournal? _journal;

    public event Action<QueueItem, PartState, PartFailure?>? PartChanged;
    public event Action<string>? Notice;
    /// <summary>O arquivo chegou inteiro ao PS3 com este nome (pode diferir do local, se já havia outro igual lá).</summary>
    public event Action<QueueItem, string>? SentAs;
    public event Action<QueueItem, SendProgress>? SendProgressChanged;

    /// <summary>Repassa o progresso na hora, sem depender de contexto de sincronização.</summary>
    private sealed class InlineProgress(Action<SendProgress> report) : IProgress<SendProgress>
    {
        public void Report(SendProgress value) => report(value);
    }

    /// <param name="journal">Diário em disco: cada mudança de fase é anotada, e a fila que termina o apaga.</param>
    public InstallQueue(IWebMan web, ISender sender, SentRegistry reg, IClock clock, QueueJournal? journal = null)
    {
        _journal = journal;
        _web = web;
        _sender = sender;
        _reg = reg;
        _clock = clock;
    }

    public Task<IReadOnlyList<SkippedGame>> RunAsync(IReadOnlyList<QueueItem> items, CancellationToken ct) =>
        RunAsync(items.Select(i => new QueueWork(i)).ToList(), ct);

    /// <summary>Roda a fila; cada parte começa do passo indicado (fila retomada). Cancelada, deixa o diário para depois.</summary>
    public async Task<IReadOnlyList<SkippedGame>> RunAsync(IReadOnlyList<QueueWork> work, CancellationToken ct)
    {
        var skipped = new List<SkippedGame>();
        var monitor = new InstallMonitor(_web, _clock, m => Notice?.Invoke(m));
        _journal?.Begin(work.Select(w => (w.Item, w.Step switch
        {
            ResumeStep.Install => JournalPhase.Sent,
            ResumeStep.WatchInstall => JournalPhase.InstallRequested,
            _ => JournalPhase.Waiting,
        }, w.RemoteName)));
        foreach (var w in work) PartChanged?.Invoke(w.Item, PartState.Waiting, null);

        string? deadGame = null;          // jogo que falhou ou foi pulado
        PartState deadState = PartState.Failed;
        PartFailure? deadReason = null;

        foreach (var w in work)
        {
            var item = w.Item;
            if (deadGame != null && item.GameKey == deadGame)
            {
                End(item, deadState, deadReason);
                continue;
            }
            deadGame = null;

            var fail = await RunPartAsync(w, monitor, ct);
            if (fail is { } f)
            {
                deadGame = item.GameKey;
                deadState = f.State;
                deadReason = f.Info;
                End(item, f.State, f.Info);
                if (f.State == PartState.Skipped)
                    skipped.Add(new SkippedGame(item.GameKey, item.Title, f.StalledFor));
            }
        }

        try { await _web.RefreshAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { Notice?.Invoke(Say.In("Não foi possível atualizar a lista de jogos do PS3.", "Could not update the PS3's game list.", "No se pudo actualizar la lista de juegos de la PS3.")); }
        _journal?.Clear();   // tudo teve um resultado: não há o que retomar
        return skipped;
    }

    /// <summary>Resultado de uma parte: vai para o diário e para a tela.</summary>
    private void End(QueueItem item, PartState state, PartFailure? failure)
    {
        _journal?.Set(item, state switch
        {
            PartState.Done => JournalPhase.Done,
            PartState.Unconfirmed => JournalPhase.Unconfirmed,
            PartState.Skipped => JournalPhase.Skipped,
            _ => JournalPhase.Failed,
        });
        PartChanged?.Invoke(item, state, failure);
    }

    private bool _saveWarned;

    /// <summary>O registro de envios não pôde ser gravado: a fila segue, e a pessoa fica sabendo uma vez.</summary>
    private void WarnIfNotSaved()
    {
        if (!_reg.SaveFailed || _saveWarned) return;
        _saveWarned = true;
        Notice?.Invoke(Say.In("Não foi possível gravar o registro de envios neste computador (disco cheio ou sem acesso). O envio continua, mas o programa pode não reconhecer depois o que enviou agora.",
            "Could not save the record of what was sent on this computer (full disk or no access). The sending goes on, but later the program may not recognise what it sent now.", "No se pudo escribir el registro de envíos en este PC (disco lleno o sin acceso). El envío continúa, pero puede que más adelante el programa no reconozca lo que envió ahora."));
    }

    private sealed record Failure(PartState State, PartFailure Info, TimeSpan StalledFor);

    /// <summary>Processa uma parte; null = Done.</summary>
    private async Task<Failure?> RunPartAsync(QueueWork work, InstallMonitor monitor, CancellationToken ct)
    {
        var item = work.Item;
        string name;
        if (work.Step == ResumeStep.Send || work.RemoteName is null)
        {
            // 1. Espaço: livre >= 2×parte + 2 GB. Sem resposta aqui, o envio decide.
            WebManInfo? info;
            try { info = await _web.ProbeAsync(ct); }
            catch (Exception e) when (e is not OperationCanceledException) { info = null; }
            if (info?.FreeGb is double free && free < 2 * item.SizeBytes / Gb + ReserveGb)
                return new Failure(PartState.Failed,
                    new PartFailure(FailureKind.Space, FreeGb: free, NeededGb: 2 * item.SizeBytes / Gb + ReserveGb), TimeSpan.Zero);

            // 2. Enviar e registrar.
            _journal?.Set(item, JournalPhase.Sending);
            string? stamp;
            try { stamp = await Task.Run(() => SourceStamp.Of(item.LocalPath), ct); }
            catch (LocalFileException) { stamp = null; }   // quem vai ler o arquivo é o envio, e é ele que diz o que houve
            PartChanged?.Invoke(item, PartState.Sending, null);
            try
            {
                // Registra antes do primeiro byte: um parcial interrompido é reconhecido como nosso e retomado na próxima vez.
                name = await _sender.SendAsync(item.LocalPath, item.RemoteDir, new InlineProgress(sp => SendProgressChanged?.Invoke(item, sp)), ct,
                    n => { _reg.Add(item.RemoteDir + n, item.SizeBytes, stamp); WarnIfNotSaved(); _journal?.Set(item, JournalPhase.Sending, n); });
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return new Failure(PartState.Failed, new PartFailure(PartFailure.KindOf(e), e), TimeSpan.Zero);
            }
            SentAs?.Invoke(item, name);
            _reg.Add(item.RemoteDir + name, item.SizeBytes, stamp);
            _journal?.Set(item, JournalPhase.Sent, name);
        }
        else
        {
            name = work.RemoteName;   // fila retomada: o arquivo já está no PS3
        }
        var remotePath = item.RemoteDir + name;

        if (item.Kind != ItemKind.Package)
        {
            End(item, PartState.Done, null);
            return null;
        }

        // 3. Instalar e acompanhar.
        PartChanged?.Invoke(item, PartState.Installing, null);
        var titleId = PkgHeader.Read(item.LocalPath)?.TitleId;
        var gameDir = titleId == null ? null : GameDirRoot + titleId;

        // Retomada com a instalação já pedida antes: primeiro observar, para não pedir de novo no meio de uma instalação.
        if (work.Step == ResumeStep.WatchInstall && work.RemoteName is not null
            && await monitor.WatchResumedAsync(item.RemoteDir, name, item.SizeBytes, gameDir, ct))
        {
            _reg.Remove(remotePath);   // o PS3 terminou sozinho e apagou o PKG
            End(item, PartState.Done, null);
            return null;
        }

        // Pacote pequeno não some de packages/ ao terminar: a prova da instalação é a pasta de jogos mudar.
        var small = item.SizeBytes < InstallMonitor.SmallBytes;
        var gamesBefore = small ? await ListOrNullAsync(GameDirRoot, ct) : null;
        if (await RequestInstallAsync(remotePath, ct) is { } refused)
            // Só chega aqui com o PS3 respondendo e recusando o pedido: não é queda de conexão.
            return new Failure(PartState.Failed, new PartFailure(FailureKind.InstallRefused, refused), TimeSpan.Zero);
        _journal?.Set(item, JournalPhase.InstallRequested);

        var outcome = await monitor.WatchAsync(item.RemoteDir, name, item.SizeBytes, gameDir, ct);
        if (!outcome.Done)
            return new Failure(PartState.Skipped, new PartFailure(FailureKind.Stalled), outcome.StalledFor);

        if (outcome.PkgVanished)
        {
            _reg.Remove(remotePath);   // o PS3 apagou o PKG: instalado
        }
        else if (gamesBefore != null && Changed(gamesBefore, await ListOrNullAsync(GameDirRoot, ct)))
        {
            // Instalação provada pela pasta de jogos. O arquivo é nosso: não precisa ficar ocupando espaço.
            // Recusa do PS3 ao apagar = fica para depois.
            if (_reg.IsOurs(remotePath))
            {
                try { await _web.DeleteAsync(remotePath, ct); _reg.Remove(remotePath); }
                catch (Exception e) when (e is not OperationCanceledException) { }
            }
        }
        else
        {
            // Nenhuma prova: o pacote fica no PS3 (a pessoa pode instalá-lo por lá) e o resultado diz a verdade.
            End(item, PartState.Unconfirmed, null);
            return null;
        }
        End(item, PartState.Done, null);
        return null;
    }

    /// <summary>
    /// Pede a instalação até o webMAN aceitar; null = aceito. PS3 sem resposta: espera ele voltar e repete o pedido, sem
    /// limite e sem contar tempo para o pulo. Só desiste (devolve o erro) se o PS3 responde mas recusa o pedido
    /// <see cref="InstallMonitor.VerifyTries"/> vezes seguidas — aí a parte falha, nunca é dada como concluída.
    /// </summary>
    private async Task<Exception?> RequestInstallAsync(string remotePath, CancellationToken ct)
    {
        var noted = false;
        var refusals = 0;
        while (true)
        {
            try { await _web.InstallAsync(remotePath, ct); return null; }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (await ProbeOrNullAsync(ct) != null)
                {
                    if (++refusals >= InstallMonitor.VerifyTries) return e;
                    await _clock.Delay(InstallMonitor.VerifyGap, ct);
                    continue;
                }
            }

            refusals = 0;
            if (!noted) { noted = true; Notice?.Invoke(InstallMonitor.NoAnswerNotice); }
            do await _clock.Delay(InstallMonitor.PollSmall, ct);
            while (await ProbeOrNullAsync(ct) == null);
            if (noted) { noted = false; Notice?.Invoke(InstallMonitor.AnswerBackNotice); }
        }
    }

    private async Task<IReadOnlyList<RemoteEntry>?> ListOrNullAsync(string dir, CancellationToken ct)
    {
        try { return await _web.ListAsync(dir, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    /// <summary>Pasta nova ou com data nova; leitura que falhou não prova nada.</summary>
    private static bool Changed(IReadOnlyList<RemoteEntry> before, IReadOnlyList<RemoteEntry>? after)
    {
        if (after == null) return false;
        var old = before.Select(e => (e.Name, e.Modified)).ToHashSet();
        return after.Any(e => !old.Contains((e.Name, e.Modified)));
    }

    private async Task<WebManInfo?> ProbeOrNullAsync(CancellationToken ct)
    {
        try { return await _web.ProbeAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }
}
