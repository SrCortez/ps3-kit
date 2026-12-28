using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Errors;
using PS3Kit.App.Progress;
using PS3Kit.App.Services;
using PS3Kit.Core.Connect;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>
/// The "Fila" screen: files dropped or picked become a list of games with their parts; "Enviar e instalar" runs them one by one
/// (<see cref="InstallQueue"/>), with the speed, the free space and the taskbar. The PC is kept awake while the queue runs.
/// </summary>
public sealed partial class QueueViewModel : ObservableObject
{
    /// <summary>Below this size the measured speed says nothing about the network (the transfer is over before it settles).</summary>
    private const long MinBytesForSpeedHint = 100L * 1024 * 1024;

    private readonly IPs3Network _net;
    private readonly SentRegistry _registry;
    private readonly IDialogService _dialogs;
    private readonly ITaskbarProgress _taskbar;
    private readonly Func<IDisposable> _keepAwake;
    private readonly QueueJournal? _journal;
    private readonly List<QueueItem> _pending = [];
    private readonly Dictionary<QueueItem, PartRow> _rows = [];
    private CancellationTokenSource? _cts;
    /// <summary>The warning banners that belong to a file in the queue: they leave the screen with it.</summary>
    private readonly List<(string Path, string Line)> _warnings = [];
    private SynchronizationContext? _ui;

    /// <param name="journal">The queue kept on disk, so a run cut short (program closed, PC off) can go on later.</param>
    public QueueViewModel(IPs3Network net, SentRegistry registry, IDialogService dialogs, ITaskbarProgress taskbar, Func<IDisposable>? keepAwake = null,
        QueueJournal? journal = null)
    {
        _journal = journal;
        _net = net;
        _registry = registry;
        _dialogs = dialogs;
        _taskbar = taskbar;
        _keepAwake = keepAwake ?? Core.KeepAwake.Start;
    }

    /// <summary>The queue ran to the end: the main screen shows the summary.</summary>
    public event Action<SummaryViewModel>? Finished;

    public ObservableCollection<GameRow> Games { get; } = [];

    /// <summary>Banners: the files that were refused, and the connection hints (slow Wi-Fi, FTP blocked).</summary>
    public ObservableCollection<string> Rejected { get; } = [];

    public ObservableCollection<string> Hints { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(StartDisabledReason), nameof(Ps3Text))]
    public partial Ps3Session? Session { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(CancelCommand), nameof(AddFilesCommand), nameof(AddFolderCommand), nameof(ClearCommand))]
    [NotifyPropertyChangedFor(nameof(StartDisabledReason), nameof(ClearDisabledReason), nameof(AddDisabledReason), nameof(IsIdle))]
    public partial bool IsRunning { get; private set; }

    /// <summary>The files picked are being read (a big folder takes a while); nothing else goes in or starts meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(AddFilesCommand), nameof(AddFolderCommand), nameof(ClearCommand))]
    [NotifyPropertyChangedFor(nameof(StartDisabledReason), nameof(ClearDisabledReason), nameof(AddDisabledReason))]
    public partial bool IsReading { get; private set; }

    /// <summary>Whether a save is being copied to or from the PS3 (the "Saves" screen): the queue waits for it.</summary>
    internal Func<bool> SaveCopying { get; set; } = () => false;

    internal void SaveCopyChanged()
    {
        OnPropertyChanged(nameof(StartDisabledReason));
        StartCommand.NotifyCanExecuteChanged();
    }

    public bool IsIdle => !IsRunning;

    /// <summary>"Modo rede instável (o PS3 puxa)": the next run uses <see cref="PullSender"/> instead of FTP.</summary>
    [ObservableProperty] public partial bool PullMode { get; set; }

    /// <summary>The PS3 shows a notice on the TV at the end of each game and beeps at the end of the queue.</summary>
    [ObservableProperty] public partial bool NotifyOnTv { get; set; } = true;

    /// <summary>Turn the PS3 off after a queue in which everything ended confirmed. Off by default; never kept for the next queue.</summary>
    [ObservableProperty] public partial bool ShutdownWhenDone { get; set; }

    /// <summary>A notice on the TV. Best effort: it must never turn into a failure of the queue. No accents: the text goes in the address.</summary>
    private async Task TellTvAsync(Ps3Session session, string text, bool beep)
    {
        if (!NotifyOnTv) return;
        try
        {
            await session.Web.GetAsync("/popup.ps3/" + Uri.EscapeDataString(TvText(text)), CancellationToken.None);
            if (beep) await session.Web.GetAsync("/beep.ps3?1", CancellationToken.None);
        }
        catch (Exception e) when (e is WebManUnreachableException or HttpRequestException or IOException)
        {
            // The notice is a courtesy; the result is on this screen anyway.
        }
    }

    /// <summary>Plain ASCII, short: accents become their base letter and anything else odd becomes a space.</summary>
    internal static string TvText(string text)
    {
        var plain = new System.Text.StringBuilder();
        foreach (var c in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            plain.Append(c is >= ' ' and <= '~' && c is not ('/' or '?' or '&' or '%' or '$' or '#') ? c : ' ');
        }
        var s = string.Join(' ', plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= 120 ? s : s[..120];
    }

    /// <summary>After the queue: the last notice on the TV and, if asked and safe, turning the PS3 off.</summary>
    private async Task AfterQueueAsync(Ps3Session session, SummaryViewModel summary)
    {
        var problems = summary.Failed.Count + summary.Skipped.Count + summary.Unconfirmed.Count;
        if (summary.Done.Count + problems == 0) return;
        await TellTvAsync(session, problems == 0
            ? string.Format(Format.PtBr, Strings.Tv_QueueDone, summary.Done.Count)
            : string.Format(Format.PtBr, Strings.Tv_QueueDoneWithProblems, summary.Done.Count, problems), beep: true);

        if (!ShutdownWhenDone) return;
        ShutdownWhenDone = false;
        if (problems > 0 || summary.Done.Count == 0 || _pending.Count > 0)
        {
            Notice = Strings.Queue_ShutdownNotSafe;
            return;
        }
        try
        {
            await session.Web.GetAsync("/shutdown.ps3", CancellationToken.None);
            Notice = Strings.Queue_ShutdownDone;
        }
        catch (Exception e) when (e is WebManUnreachableException or HttpRequestException or IOException)
        {
            Notice = Strings.Queue_ShutdownFailed;
        }
    }

    [ObservableProperty] public partial string? FreeSpaceText { get; private set; }
    [ObservableProperty] public partial string? SpeedText { get; private set; }
    [ObservableProperty] public partial string? RemainingText { get; private set; }
    [ObservableProperty] public partial string? ProgressTitle { get; private set; }
    [ObservableProperty] public partial string? ProgressDetail { get; private set; }
    [ObservableProperty] public partial double ProgressValue { get; private set; }
    /// <summary>The PS3 is installing: nothing is being sent, so the bar only shows activity and speed/time left are hidden.</summary>
    [ObservableProperty] public partial bool IsInstalling { get; private set; }
    [ObservableProperty] public partial string? Notice { get; private set; }

    public string? Ps3Text => Session is { } s ? string.Format(Format.PtBr, Strings.Queue_Ps3Line, s.Ip, s.Info.Firmware ?? Strings.Connect_Unknown, s.Info.Version ?? Strings.Connect_Unknown,
        s.Info.Edition is { Length: > 0 } ed ? $" ({ed})" : "") : null;

    public bool HasRejected => Rejected.Count > 0;
    public bool HasHints => Hints.Count > 0;
    public bool IsEmpty => Games.Count == 0;

    public string EmptyText => Strings.Queue_Empty;

    public string StartDisabledReason =>
        IsRunning ? Strings.Reason_QueueRunning
        : IsReading ? Strings.Reason_ReadingFiles
        : SaveCopying() ? Strings.Reason_SaveCopying
        : Session is null ? Strings.Reason_NotConnected
        : _pending.Count == 0 ? Strings.Reason_QueueEmpty : "";

    public string ClearDisabledReason => IsRunning ? Strings.Reason_QueueRunning : IsReading ? Strings.Reason_ReadingFiles : _pending.Count == 0 ? Strings.Reason_QueueEmpty : "";

    public string AddDisabledReason => IsRunning ? Strings.Reason_QueueRunning : IsReading ? Strings.Reason_ReadingFiles : "";

    /// <summary>The question asked, after the run, for a game that stood still and was skipped (exact text of the spec).</summary>
    public static string SkippedPrompt(SkippedGame game) =>
        string.Format(Format.PtBr, Strings.Summary_SkippedPrompt, game.Title, (int)game.StalledFor.TotalMinutes);

    public void Attach(Ps3Session session)
    {
        Session = session;
        // The record of what was sent, and the queue kept on disk, belong to one console.
        _registry.Use(session.Info.ConsoleId);
        _journal?.UseConsole(session.Info.ConsoleId);
        FreeSpaceText = FreeText(session.Info.FreeGb);
        Hints.Clear();
        foreach (var h in session.Hints) Hints.Add(HintTexts.For(h));
        OnPropertyChanged(nameof(HasHints));
        _ui ??= SynchronizationContext.Current;
        InstalledCheck = ReadInstalledAsync(session);
        OfferResume();
    }

    /// <summary>
    /// A queue that did not end last time (the program was closed, or the PC went off): asks whether to go on. "Sim" puts what is
    /// left back in the list; what each part still needs is worked out against the PS3 when the run starts. "Não" forgets it
    /// (what is already on the PS3 stays there, and stays in the record of what was sent).
    /// </summary>
    private void OfferResume()
    {
        if (_journal is null || IsRunning || _resumeOffered) return;
        // A queue kept for another console is not offered here: its parts were sent to that one.
        if (_journal.SavedConsoleId is { } kept && Session?.Info.ConsoleId is { } here && kept != here) return;
        _resumeOffered = true;
        var left = _journal.Load().Where(e => !e.IsFinal).ToList();
        // Parts already in the list are the ones this very session stopped: nothing to ask.
        left.RemoveAll(e => _pending.Any(p => string.Equals(p.LocalPath, e.LocalPath, StringComparison.OrdinalIgnoreCase)));
        if (left.Count == 0) return;

        var games = left.Select(e => e.GameKey).Distinct().Count();
        if (!_dialogs.Confirm(string.Format(Format.PtBr, Strings.Resume_Question, left.Count, games)))
        {
            _journal.Clear();
            return;
        }

        Rejected.Clear();
        var back = new List<QueueItem>();
        foreach (var e in left)
        {
            // A part still to be sent needs its file; one already on the PS3 does not.
            var needsFile = e.Phase is JournalPhase.Waiting or JournalPhase.Sending || e.RemoteName is null;
            if (needsFile && !File.Exists(e.LocalPath) && !(e.Kind == ItemKind.GameFolder && Directory.Exists(e.LocalPath)))
                Rejected.Add(string.Format(Format.PtBr, Strings.Queue_RejectedLine, Path.GetFileName(e.LocalPath), Strings.Resume_FileGone));
            else
                back.Add(e.ToItem());
        }
        OnPropertyChanged(nameof(HasRejected));
        AddItems(back);
    }

    private bool _resumeOffered;

    private static readonly (ItemKind Kind, string Text)[] DiscChoices =
    [
        (ItemKind.Ps3Iso, Strings.Ask_Ps3), (ItemKind.Ps2Iso, Strings.Ask_Ps2), (ItemKind.Ps1Iso, Strings.Ask_Ps1),
        (ItemKind.PspIso, Strings.Ask_Psp), (ItemKind.DvdIso, Strings.Ask_Dvd), (ItemKind.BluRayIso, Strings.Ask_BluRay),
    ];

    /// <summary>The game folders the PS3 has (names in /dev_hdd0/game/); null until read, or when it could not be read.</summary>
    private HashSet<string>? _onPs3;

    /// <summary>The last reading of the PS3's game folders; the tests wait on it.</summary>
    internal Task InstalledCheck { get; private set; } = Task.CompletedTask;

    private async Task ReadInstalledAsync(Ps3Session session)
    {
        try
        {
            var folders = await session.Web.ListAsync(InstallQueue.GameDirRoot, CancellationToken.None);
            _onPs3 = folders.Where(f => f.IsFolder).Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _onPs3 = null;   // no list, no remark: silence is better than a wrong warning
        }
        OnUi(ShowAlreadyOnPs3);
    }

    /// <summary>Marks the games whose id already has a folder on the PS3. It never blocks: an update or extra content has the same id.</summary>
    private void ShowAlreadyOnPs3()
    {
        foreach (var game in Games)
        {
            var hit = _onPs3 is null ? null : game.TitleIds.FirstOrDefault(_onPs3.Contains);
            game.Note = hit is null ? null : string.Format(Format.PtBr, Strings.Queue_AlreadyOnPs3, hit);
        }
    }

    /// <summary>
    /// Where each part starts. A part the journal knows as already sent is checked against the PS3 first, so an install that is
    /// still running is never asked for twice; a part the PS3 finished by itself comes back in <paramref name="alreadyDone"/>.
    /// </summary>
    private async Task<IReadOnlyList<QueueWork>> PlanAsync(Ps3Session session, IReadOnlyList<QueueItem> items, List<QueueItem> alreadyDone, CancellationToken ct)
    {
        // A queue kept for another console says nothing about this one: what it calls "sent" or "installing" happened there.
        var fromAnother = _journal?.SavedConsoleId is { } kept && session.Info.ConsoleId is { } here && kept != here;
        var known = (fromAnother ? [] : _journal?.Load() ?? [])
            .Where(e => !e.IsFinal && e.Phase is JournalPhase.Sent or JournalPhase.InstallRequested && e.RemoteName is not null)
            .ToDictionary(e => e.LocalPath, StringComparer.OrdinalIgnoreCase);
        var sentBefore = items.Where(i => known.ContainsKey(i.LocalPath)).ToList();
        if (sentBefore.Count == 0) return items.Select(i => new QueueWork(i)).ToList();

        var plan = (await QueueReconciler.PlanAsync(sentBefore.Select(i => known[i.LocalPath]).ToList(), session.Web, ct))
            .ToDictionary(w => w.Item.LocalPath, StringComparer.OrdinalIgnoreCase);
        var work = new List<QueueWork>();
        foreach (var item in items)
        {
            if (!known.ContainsKey(item.LocalPath)) work.Add(new QueueWork(item));
            else if (plan.TryGetValue(item.LocalPath, out var w)) work.Add(w with { Item = item });
            else alreadyDone.Add(item);
        }
        return work;
    }

    /// <summary>Files and folders dropped on the screen or picked: folders are read with everything inside.</summary>
    /// <param name="titles">The name to show for a file (full path → name) when the caller knows better than the file name: a theme of the catalogue.</param>
    /// <returns>False when the queue takes nothing now (it is running): whoever sent the files must not say they are in it.</returns>
    public bool AddFiles(IEnumerable<string> paths, IReadOnlyDictionary<string, string>? titles = null)
    {
        if (!CanAdd()) return false;
        // Folders go as they are: the classifier tells a game in folder form from a folder of files to send.
        Take(ItemClassifier.Build(paths), titles);
        return true;
    }

    /// <summary>The same, with the files read away from the screen's thread: a folder with thousands of files would freeze it.</summary>
    public async Task AddFilesAsync(IEnumerable<string> paths)
    {
        if (!CanAdd()) return;
        var list = paths.ToList();
        IsReading = true;
        try
        {
            var result = await Task.Run(() => ItemClassifier.Build(list));
            Take(result, null);
        }
        finally { IsReading = false; }
    }

    private void Take(ClassifyResult result, IReadOnlyDictionary<string, string>? titles)
    {
        Rejected.Clear();
        _warnings.Clear();
        foreach (var (path, reason) in result.Rejected)
            Rejected.Add(string.Format(Format.PtBr, Strings.Queue_RejectedLine, Path.GetFileName(path), reason));
        foreach (var (path, text) in result.Warnings)
        {
            var line = string.Format(Format.PtBr, Strings.Queue_WarningLine, Path.GetFileName(path), text);
            Rejected.Add(line);
            _warnings.Add((Path.GetFullPath(path), line));
        }
        var items = result.Items.ToList();
        // A disc image the program could not place: the person says what it is, instead of the program guessing.
        foreach (var path in result.Unknown)
        {
            var choice = _dialogs.Choose(string.Format(Format.PtBr, Strings.Ask_DiscQuestion, Path.GetFileName(path)), DiscChoices.Select(c => c.Text).ToList());
            if (choice is { } i && i >= 0 && i < DiscChoices.Length)
            {
                var disc = ItemClassifier.As(path, DiscChoices[i].Kind);
                items.Add(disc);
                // The cover picked together with it goes along, now that there is a folder to send it to.
                items.AddRange(result.PendingCovers.Where(c => c.Disc == path).Select(c => ItemClassifier.CoverFor(disc, c.Cover)));
            }
            else Rejected.Add(string.Format(Format.PtBr, Strings.Queue_RejectedLine, Path.GetFileName(path), Strings.Ask_NotSent));
        }
        OnPropertyChanged(nameof(HasRejected));
        if (titles is not null)
            items = [.. items.Select(i => titles.FirstOrDefault(t => string.Equals(Path.GetFullPath(t.Key), i.LocalPath, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } title
                ? i with { Title = title } : i)];
        AddItems(items);
    }

    private void DropWarningsOfWhatLeft()
    {
        foreach (var (path, line) in _warnings)
            if (!_pending.Any(p => string.Equals(Path.GetFullPath(p.LocalPath), path, StringComparison.OrdinalIgnoreCase)))
                Rejected.Remove(line);
        OnPropertyChanged(nameof(HasRejected));
    }

    /// <summary>Puts items in the queue (a file already there is not added twice) and redraws the list in queue order.</summary>
    public void AddItems(IEnumerable<QueueItem> items)
    {
        foreach (var item in items)
        {
            if (_pending.Any(p => string.Equals(p.LocalPath, item.LocalPath, StringComparison.OrdinalIgnoreCase))) continue;
            _pending.Add(item);
        }
        _pending.Sort((a, b) =>
        {
            var c = string.Compare(a.GameKey, b.GameKey, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : a.Part.CompareTo(b.Part);
        });
        Rebuild();
    }

    private void Rebuild()
    {
        Games.Clear();
        _rows.Clear();
        foreach (var group in _pending.GroupBy(i => i.GameKey))
        {
            var first = group.First();
            var headers = first.Kind != ItemKind.Package ? []
                : group.Select(i => (Item: i, Info: PkgHeader.Read(i.LocalPath))).Where(h => h.Info is not null).ToList();
            var game = new GameRow(first.GameKey, first.Title, first.Kind)
            {
                TitleIds = headers.Select(h => h.Info!.TitleId).OfType<string>().Distinct().ToList(),
                // The first part is the game itself; the others are usually its data, update or fix.
                Family = headers.FirstOrDefault().Info?.Family ?? PkgFamily.Unknown,
                Truncated = headers.Where(h => h.Info!.IsTruncated(h.Item.SizeBytes)).Select(h => Path.GetFileName(h.Item.LocalPath)).ToList(),
            };
            foreach (var item in group)
            {
                var row = new PartRow(item);
                _rows[item] = row;
                game.Parts.Add(row);
            }
            Games.Add(game);
        }
        ShowAlreadyOnPs3();
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(StartDisabledReason));
        OnPropertyChanged(nameof(ClearDisabledReason));
        StartCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
    }

    private bool CanAdd() => !IsRunning && !IsReading;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddFiles()
    {
        var files = _dialogs.PickFiles();
        if (files.Count > 0) await AddFilesAsync(files);
    }

    /// <summary>A folder: a PS3 game in folder form goes as one item; any other folder gives the files inside it.</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task AddFolder()
    {
        if (_dialogs.PickFolder() is { } folder) await AddFilesAsync([folder]);
    }

    private bool CanClear() => !IsRunning && !IsReading && _pending.Count > 0;

    [RelayCommand(CanExecute = nameof(CanClear))]
    private void Clear()
    {
        _pending.Clear();
        _journal?.Clear();   // the person emptied the list: there is nothing left to go on with
        Rejected.Clear();
        OnPropertyChanged(nameof(HasRejected));
        Rebuild();
    }

    private bool CanStart() => !IsRunning && !IsReading && !SaveCopying() && Session is not null && _pending.Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var session = Session!;
        var items = _pending.ToList();
        var outcome = new Dictionary<QueueItem, (PartState State, string? Reason)>();
        var logged = new HashSet<PartFailure>(ReferenceEqualityComparer.Instance);
        var sentAs = new Dictionary<QueueItem, string>();
        _ui = SynchronizationContext.Current;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        Notice = null;
        var keepAwake = _keepAwake();
        var operation = new OperationProgress(_taskbar);
        var totalBytes = items.Sum(i => i.SizeBytes);
        long doneBytes = 0;
        var index = items.Select((item, i) => (item, i)).ToDictionary(x => x.item, x => x.i);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var eta = new QueueEta(() => watch.Elapsed * _net.TimeScale, items.Select(i => (i.SizeBytes, i.Kind == ItemKind.Package)).ToList());
        void ShowRemaining()
        {
            TimeSpan? left;
            lock (eta) left = eta.Remaining;
            RemainingText = left is { } r ? string.Format(Format.PtBr, Strings.Queue_Remaining, ProgressEta.Text(r)) : null;
        }
        // Times of each part, for the send record: when it began to be sent, how long that took, and when the install began.
        var timing = new Dictionary<QueueItem, (TimeSpan SendStart, TimeSpan? SendTook, double Speed, TimeSpan? InstallStart)>();
        void Record(QueueItem item, PartState state)
        {
            var now = watch.Elapsed;
            timing.TryGetValue(item, out var t);
            var known = timing.ContainsKey(item);
            switch (state)
            {
                case PartState.Sending:
                    timing[item] = (now, null, 0, null);
                    break;
                case PartState.Installing when known:
                    timing[item] = (t.SendStart, now - t.SendStart, t.Speed, now);
                    break;
                case PartState.Done or PartState.Unconfirmed or PartState.Failed or PartState.Skipped:
                    var sendTook = !known ? (TimeSpan?)null : t.SendTook ?? now - t.SendStart;
                    SendLog.Default.Write(new SendLogEntry(Path.GetFileName(item.LocalPath), item.SizeBytes, sendTook?.TotalSeconds,
                        known && t.Speed > 0 ? t.Speed : null, t.InstallStart is { } at ? (now - at).TotalSeconds : null, state.ToString()));
                    break;
            }
        }
        using var ticking = new CancellationTokenSource();
        _ = RefreshRemainingAsync(ShowRemaining, ticking.Token);
        IReadOnlyList<SkippedGame>? skipped = null;
        var failed = false;
        try
        {
            var finishedAlone = new List<QueueItem>();
            var work = await PlanAsync(session, items, finishedAlone, _cts.Token);
            foreach (var item in finishedAlone)
            {
                // The PS3 finished this install by itself while the program was closed.
                lock (outcome) outcome[item] = (PartState.Done, null);
                if (_rows.TryGetValue(item, out var row)) row.State = PartState.Done;
                lock (eta) eta.PartEnded(index[item], installed: false);
                doneBytes += item.SizeBytes;
            }

            await using var lease = _net.CreateSender(session, PullMode, _registry);
            var queue = new InstallQueue(session.Web, lease.Sender, _registry, _net.Clock, _journal);
            queue.Notice += text => OnUi(() => Notice = text);
            queue.SentAs += (item, name) => { lock (sentAs) sentAs[item] = name; };
            queue.PartChanged += (item, state, failure) =>
            {
                var reason = failure is null ? null : FailureTexts.ForScreenAndLog(failure, item.Title, logged);
                // The outcome is kept at once (the summary is built from it); the screen follows on its own thread.
                bool gameDone;
                lock (outcome)
                {
                    outcome[item] = (state, reason);
                    var parts = items.Where(i => i.GameKey == item.GameKey).ToList();
                    // One notice per game, and none for the last game: the end of the queue has its own.
                    gameDone = state == PartState.Done && parts.All(i => outcome.TryGetValue(i, out var o) && o.State == PartState.Done)
                        && items.Any(i => !outcome.TryGetValue(i, out var o) || !PartRow.HasEnded(o.State));
                }
                if (gameDone) _ = TellTvAsync(session, string.Format(Format.PtBr, Strings.Tv_GameDone, item.Title), beep: false);
                OnUi(() => ShowPart(item, state, reason));
            };
            void ShowPart(QueueItem item, PartState state, string? reason)
            {
                if (_rows.TryGetValue(item, out var row)) { row.State = state; row.Reason = reason; }
                if (state is PartState.Installing or PartState.Done && item.SizeBytes >= MinBytesForSpeedHint) CheckSpeed();
                Record(item, state);
                lock (eta)
                {
                    if (state == PartState.Sending) eta.SendStarted(index[item]);
                    if (state == PartState.Installing) eta.InstallStarted(index[item]);
                    if (PartRow.HasEnded(state)) eta.PartEnded(index[item], state == PartState.Done);
                }
                if (PartRow.HasEnded(state))
                {
                    doneBytes += item.SizeBytes;
                    ProgressValue = totalBytes > 0 ? 100.0 * doneBytes / totalBytes : 0;
                }
                if (state == PartState.Sending)
                {
                    IsInstalling = false;
                    ProgressTitle = string.Format(Format.PtBr, Strings.Queue_SendingTitle, item.Title, item.Part);
                }
                if (state == PartState.Installing)
                {
                    // Nothing is being sent now: a send bar with "0,0 MB/s" would contradict the title. The time left stays:
                    // it is for the whole queue, install included.
                    IsInstalling = true;
                    SpeedText = null;
                    ShowRemaining();
                    ProgressTitle = string.Format(Format.PtBr, Strings.Queue_InstallingTitle, item.Title, item.Part);
                    ProgressDetail = items.IndexOf(item) < items.Count - 1 ? Strings.Queue_InstallingNext : Strings.Queue_InstallingLast;
                }
            }
            queue.SendProgressChanged += (item, p) => OnUi(() =>
            {
                _lastSpeed = p.BytesPerSecond;
                var sent = doneBytes + p.Sent;
                ProgressValue = totalBytes > 0 ? 100.0 * sent / totalBytes : 0;
                // Connection lost mid-send: "0,0 MB/s" alone looked like a frozen program. Say what is happening instead.
                SpeedText = p.Waiting ? null : Format.Speed(p.BytesPerSecond);
                ProgressDetail = p.Waiting
                    ? Strings.Queue_SendWaiting
                    : string.Format(Format.PtBr, Strings.Queue_ProgressDetail, Format.Size(sent), Format.Size(totalBytes));
                operation.Report(sent, totalBytes);
                if (timing.TryGetValue(item, out var t) && p.BytesPerSecond > 0) timing[item] = t with { Speed = p.BytesPerSecond };
                lock (eta) eta.SendProgress(index[item], p.Sent);
                // Waiting for the PS3 to come back: nobody knows for how long.
                if (p.Waiting) RemainingText = null;
                else ShowRemaining();
            });

            skipped = await queue.RunAsync(work, _cts.Token);
            await RefreshFreeSpaceAsync(session);
            await ReadInstalledAsync(session);
        }
        catch (OperationCanceledException)
        {
            Notice = Strings.Queue_Stopped;
        }
        catch (WebManUnreachableException)
        {
            // The PS3 did not answer while the saved queue was being checked: nothing was started and nothing is lost.
            Notice = Strings.Resume_Ps3Silent;
        }
        catch (Exception e)
        {
            failed = true;
            Notice = Strings.Queue_RunFailed;
            ErrorReporter.Show(_dialogs, e, Strings.Queue_RunFailed);
        }
        finally
        {
            ticking.Cancel();
            if (failed) _ = operation.FailAsync();
            else operation.Finish();
            keepAwake.Dispose();
            _cts.Dispose();
            _cts = null;
            IsInstalling = false;
            SpeedText = null;
            RemainingText = null;
            ProgressTitle = null;
            ProgressDetail = null;
            // With a summary to show, the queue still has its last words for the PS3 (the notice, and maybe turning it off):
            // it only counts as stopped after them, or a new queue could start and be cut by the shutdown.
            if (skipped is null) IsRunning = false;
        }

        // What ended (done, failed or skipped) leaves the list; what never started stays for the next run.
        foreach (var (item, (state, _)) in outcome)
            if (PartRow.HasEnded(state)) _pending.Remove(item);
        DropWarningsOfWhatLeft();
        Rebuild();

        if (skipped is not null)
        {
            SummaryViewModel summary;
            try
            {
                summary = BuildSummary(items, outcome, skipped);
                summary.SetPlayable(PlayRows(session, items, outcome, sentAs));
                await AfterQueueAsync(session, summary);
            }
            finally { IsRunning = false; }
            Finished?.Invoke(summary);
        }
    }

    /// <summary>While the PS3 installs nothing reports progress, so the time left is redone on a timer.</summary>
    private async Task RefreshRemainingAsync(Action show, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                OnUi(() => { if (IsRunning && IsInstalling) show(); });
            }
        }
        catch (OperationCanceledException) { }
    }

    private double _lastSpeed;

    /// <summary>A part was sent: a slow average means the PS3 is on Wi-Fi (the diagnosis says what to do).</summary>
    private void CheckSpeed()
    {
        var mbps = _lastSpeed / (1024 * 1024);
        if (_lastSpeed <= 0) return;
        foreach (var hint in ConnectionDiagnoser.Diagnose(new DiagnosisInput(null, [], true, true, true, mbps)))
        {
            var text = HintTexts.For(hint);
            if (!Hints.Contains(text)) Hints.Add(text);
        }
        OnPropertyChanged(nameof(HasHints));
    }

    private async Task RefreshFreeSpaceAsync(Ps3Session session)
    {
        try
        {
            if (await session.Web.ProbeAsync(CancellationToken.None) is { } info) FreeSpaceText = FreeText(info.FreeGb);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The free space stays as last read; the queue itself already said what happened.
        }
    }

    /// <summary>
    /// "Iniciar agora": only a PS3, PS2 or PSP game that is one image file (a cover may go with it) and that arrived whole.
    /// A plain PS2 image on HEN is left out too: webMAN takes the request and nothing opens (seen on the console, 13/12/2026).
    /// A game split in files or a PS1 game (.cue + .bin) is left out: which file the PS3 must be told to open was not verified.
    /// </summary>
    private List<PlayRow> PlayRows(Ps3Session session, IReadOnlyList<QueueItem> items, Dictionary<QueueItem, (PartState State, string? Reason)> outcome,
        Dictionary<QueueItem, string> sentAs)
    {
        var rows = new List<PlayRow>();
        foreach (var game in items.GroupBy(i => i.GameKey))
        {
            var discs = game.Where(i => i.Kind is ItemKind.Ps3Iso or ItemKind.Ps2Iso or ItemKind.PspIso && !IsCover(i.LocalPath)).ToList();
            if (session.Info.Hen && discs is [{ Kind: ItemKind.Ps2Iso } ps2] && !ps2.LocalPath.EndsWith(".bin.enc", StringComparison.OrdinalIgnoreCase)) continue;
            if (discs.Count != 1 || !game.All(i => outcome.TryGetValue(i, out var o) && o.State == PartState.Done)) continue;
            if (!sentAs.TryGetValue(discs[0], out var name)) continue;
            var path = discs[0].RemoteDir + name;
            rows.Add(new PlayRow(discs[0].Title, async () =>
            {
                if (IsRunning) return Strings.Console_QueueRunning;
                if (!_dialogs.Confirm(string.Format(Format.PtBr, Strings.Summary_PlayQuestion, discs[0].Title))) return null;
                try
                {
                    await session.Web.GetAsync("/play.ps3" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString)), CancellationToken.None);
                    return Strings.Summary_PlayDone;
                }
                catch (Exception e) when (e is WebManUnreachableException or HttpRequestException or IOException)
                {
                    return Strings.Summary_PlayFailed;
                }
            }));
        }
        // A theme only lands in the themes folder; the same webMAN request that installs a package applies a theme at once
        // (seen on the console, 13/12/2026: the menu changed with no question on the TV).
        foreach (var theme in items.Where(i => i.Kind == ItemKind.Theme))
        {
            if (!outcome.TryGetValue(theme, out var o) || o.State != PartState.Done || !sentAs.TryGetValue(theme, out var name)) continue;
            var path = theme.RemoteDir + name;
            rows.Add(new PlayRow(theme.Title, async () =>
            {
                if (IsRunning) return Strings.Console_QueueRunning;
                if (!_dialogs.Confirm(string.Format(Format.PtBr, Strings.Summary_ThemeQuestion, theme.Title))) return null;
                try
                {
                    await session.Web.InstallAsync(path, CancellationToken.None);
                    return Strings.Summary_ThemeDone;
                }
                catch (Exception e) when (e is WebManUnreachableException or HttpRequestException or IOException)
                {
                    return Strings.Summary_ThemeFailed;
                }
            }, string.Format(Format.PtBr, Strings.Summary_ApplyTheme, theme.Title)));
        }
        return rows;
    }

    private static bool IsCover(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png";

    private SummaryViewModel BuildSummary(IReadOnlyList<QueueItem> items, Dictionary<QueueItem, (PartState State, string? Reason)> outcome,
        IReadOnlyList<SkippedGame> skipped)
    {
        var done = new List<string>();
        var unconfirmed = new List<string>();
        var failures = new List<FailedRow>();
        var skippedKeys = skipped.Select(s => s.GameKey).ToHashSet();
        foreach (var game in items.GroupBy(i => i.GameKey))
        {
            if (skippedKeys.Contains(game.Key)) continue;
            var states = game.Select(i => outcome.TryGetValue(i, out var o) ? o : (PartState.Waiting, null)).ToList();
            if (states.FirstOrDefault(s => s.Item1 == PartState.Failed) is { Item1: PartState.Failed } f)
                failures.Add(new FailedRow(game.First().Title, f.Item2 ?? Strings.Summary_NoReason));
            else if (states.All(s => s.Item1 == PartState.Done))
                done.Add(game.First().Title);
            else if (states.All(s => s.Item1 is PartState.Done or PartState.Unconfirmed))
                unconfirmed.Add(game.First().Title);   // one part without proof is enough to say so for the game
        }
        var prompts = skipped.Select(s => new SkippedRow(SkippedPrompt(s), () => Requeue(s.GameKey, items))).ToList();
        return new SummaryViewModel(done, failures, prompts, unconfirmed);
    }

    /// <summary>"Sim" to a skipped game: all its parts go back to the queue.</summary>
    private void Requeue(string gameKey, IReadOnlyList<QueueItem> lastRun) => AddItems(lastRun.Where(i => i.GameKey == gameKey));

    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    public void Cancel() => _cts?.Cancel();

    private void OnUi(Action act)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) act();
        else _ui.Post(_ => act(), null);
    }

    private static string? FreeText(double? gb) =>
        gb is { } v ? string.Format(Format.PtBr, Strings.Queue_FreeSpace, v.ToString("0.0", Format.PtBr)) : null;
}
