using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.Items;
using PS3Kit.Core.Library;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>One thing on the PS3, as the "Biblioteca" screen shows it.</summary>
public sealed partial class LibraryRow : ObservableObject
{
    private readonly Func<LibraryRow, Task> _remove;

    private readonly Func<LibraryRow, Task>? _rename;
    private readonly Func<LibraryRow, Task>? _move;

    public LibraryRow(LibraryItem item, bool isOurs, Func<LibraryRow, Task> remove, Func<bool> canRemove,
        Func<LibraryRow, Task>? rename = null, Func<LibraryRow, Task>? move = null)
    {
        _rename = rename;
        _move = move;
        Item = item;
        IsOurs = isOurs;
        _remove = remove;
        _canRemove = canRemove;
        SizeBytes = item.SizeBytes;
    }

    private readonly Func<bool> _canRemove;

    public LibraryItem Item { get; }

    /// <summary>Sent by this program (it is in the record of what was sent); the rest is removed with a stronger warning.</summary>
    public bool IsOurs { get; }

    /// <summary>The game's name, when the PS3 told it; until then the folder's id.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name))]
    public partial string? Title { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial long? SizeBytes { get; set; }

    /// <summary>The size of a game folder is still being added up by the console.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SizeText))]
    public partial bool IsMeasuring { get; set; }

    public string Name => Title is { Length: > 0 } t ? string.Format(Format.PtBr, Strings.Library_TitleWithId, t, Item.Name) : Item.Name;

    public string SizeText => SizeBytes is { } b ? Format.Size(b) : IsMeasuring ? Strings.Library_Measuring : Strings.Library_NoSize;

    public string DateText => Item.Modified is { } d ? d.ToString("dd/MM/yyyy", Format.PtBr) : "";

    public string OriginText => IsOurs ? Strings.Library_SentByUs : "";

    public bool CanRemove => !Item.IsFolder;

    /// <summary>What a screen reader says for the line.</summary>
    public override string ToString() => Item.Name;

    /// <summary>Why there is no removing this item here; empty when it can be removed.</summary>
    public string RemoveReason => !Item.IsFolder ? "" : Item.Kind == LibraryKind.GameFolder ? Strings.Library_FolderNotRemovable : Strings.Library_GameNotRemovable;

    private bool CanRemoveNow() => CanRemove && _canRemove();

    /// <summary>One file in a content folder, and the program has the FTP to do it (not in the demo).</summary>
    public bool CanRename => _rename is not null && !Item.IsFolder && Item.Paths.Count == 1;

    public bool CanMove => _move is not null && LibraryRename.MoveTargets(Item).Count > 0;

    private bool CanRenameNow() => CanRename && _canRemove();
    private bool CanMoveNow() => CanMove && _canRemove();

    [RelayCommand(CanExecute = nameof(CanRenameNow))]
    private Task RenameAsync() => _rename!(this);

    [RelayCommand(CanExecute = nameof(CanMoveNow))]
    private Task MoveAsync() => _move!(this);

    [RelayCommand(CanExecute = nameof(CanRemoveNow))]
    private Task RemoveAsync() => _remove(this);
}

/// <summary>A kind of thing (installed games, PS3 images…) with its rows and how much it takes.</summary>
public sealed class LibrarySection(string title, IReadOnlyList<LibraryRow> rows)
{
    public string Title => title;
    public ObservableCollection<LibraryRow> Rows { get; } = new(rows);

    public override string ToString() => title;
}

/// <summary>
/// The "Biblioteca" screen: what is on the PS3, by kind, with sizes; what takes most space; and removing what this program
/// sent. It shows the list at once and fills in the names and sizes of the installed games one request at a time.
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    public const int BiggestCount = 5;

    private readonly IDialogService _dialogs;
    private readonly SentRegistry _registry;
    private readonly Func<bool> _queueRunning;
    private Ps3Session? _session;
    private CancellationTokenSource? _details;

    private readonly Func<Ps3Session, IRemoteRename>? _openFtp;

    /// <param name="openFtp">Null where there is no console to change (the demo): renaming and moving are not offered.</param>
    public LibraryViewModel(IDialogService dialogs, SentRegistry registry, Func<bool> queueRunning, Func<Ps3Session, IRemoteRename>? openFtp = null)
    {
        _openFtp = openFtp;
        _dialogs = dialogs;
        _registry = registry;
        _queueRunning = queueRunning;
    }

    public event Action? BackRequested;

    public ObservableCollection<LibrarySection> Sections { get; } = [];

    /// <summary>The biggest things with a known size, biggest first.</summary>
    public ObservableCollection<string> Biggest { get; } = [];

    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string? FreeText { get; private set; }
    [ObservableProperty] public partial string? Status { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool HasBiggest { get; private set; }

    /// <summary>The filling in of names and sizes started by the last load; the tests wait on it.</summary>
    internal Task Details { get; private set; } = Task.CompletedTask;

    public void Attach(Ps3Session session)
    {
        Leave();
        _session = session;
        Title = string.Format(Format.PtBr, Strings.Library_Title, session.Ip);
        Sections.Clear();
        Biggest.Clear();
        HasBiggest = false;
        FreeText = Status = null;
    }

    /// <summary>The screen left the window: the filling in of names and sizes stops asking the console.</summary>
    public void Leave()
    {
        _details?.Cancel();
        _details = null;
    }

    public void QueueStateChanged()
    {
        foreach (var row in Sections.SelectMany(s => s.Rows))
        {
            row.RemoveCommand.NotifyCanExecuteChanged();
            row.RenameCommand.NotifyCanExecuteChanged();
            row.MoveCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (_session is not { } session || IsLoading) return;
        Leave();
        IsLoading = true;
        Status = Strings.Library_Loading;
        try
        {
            var items = await LibraryReader.ReadAsync(session.Web, CancellationToken.None);
            var info = await session.Web.ProbeAsync(CancellationToken.None);
            if (!ReferenceEquals(session, _session)) return;

            Sections.Clear();
            foreach (var group in LibraryReader.Folders.Select(f => f.Kind))
            {
                var rows = items.Where(i => i.Kind == group)
                    .Select(i => new LibraryRow(i, !i.IsFolder && i.Paths.All(_registry.IsOurs), RemoveAsync, () => !_queueRunning(),
                        _openFtp is null ? null : RenameAsync, _openFtp is null ? null : MoveAsync)).ToList();
                if (rows.Count > 0) Sections.Add(new LibrarySection(string.Format(Format.PtBr, Strings.Library_SectionTitle, KindName(group), rows.Count), rows));
            }
            FreeText = info?.FreeGb is { } gb ? string.Format(Format.PtBr, Strings.Library_Free, gb) : null;
            Status = Sections.Count == 0 ? Strings.Library_Empty : null;
            ShowBiggest();

            _details = new CancellationTokenSource();
            Details = FillGamesAsync(session, _details.Token);
        }
        catch (WebManUnreachableException)
        {
            Status = Strings.Library_NoAnswer;   // what was on the screen stays there
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // "Lendo…" for ever would say nothing: the screen tells that it failed and the record keeps why.
            Status = Strings.Library_ReadFailed;
            Errors.ErrorLog.Default.Write(new Errors.ErrorInfo(Strings.Library_ReadFailed, "", Strings.Library_ReadFailed, Errors.ErrorText.DetailsOf(e)), e);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Name and size of each installed game, one request at a time so the console is never loaded with several.</summary>
    private async Task FillGamesAsync(Ps3Session session, CancellationToken ct)
    {
        var games = Sections.SelectMany(s => s.Rows).Where(r => r.Item.Kind is LibraryKind.Game or LibraryKind.GameFolder).ToList();
        foreach (var row in games) row.IsMeasuring = true;
        try
        {
            foreach (var row in games)
            {
                if (ct.IsCancellationRequested) return;
                var folder = row.Item.Kind == LibraryKind.GameFolder;
                row.Title = folder ? await LibraryReader.FolderGameTitleAsync(session.Web, row.Item.Name, ct)
                    : await LibraryReader.GameTitleAsync(session.Web, row.Item.Name, ct);
                if (ct.IsCancellationRequested) return;
                row.SizeBytes = folder ? await LibraryReader.FolderGameSizeAsync(session.Web, row.Item.Name, ct)
                    : await LibraryReader.GameSizeAsync(session.Web, row.Item.Name, ct);
                row.IsMeasuring = false;
                ShowBiggest();
            }
        }
        catch (OperationCanceledException)
        {
            // The person left the screen.
        }
        finally
        {
            foreach (var row in games) row.IsMeasuring = false;
        }
    }

    private void ShowBiggest()
    {
        Biggest.Clear();
        foreach (var row in Sections.SelectMany(s => s.Rows).Where(r => r.SizeBytes is > 0).OrderByDescending(r => r.SizeBytes).Take(BiggestCount))
            Biggest.Add(string.Format(Format.PtBr, Strings.Library_BiggestLine, row.Name, row.SizeText));
        HasBiggest = Biggest.Count > 0;
    }

    /// <summary>
    /// Removes one item. Locks: it is not an installed game's folder, every path is a file directly inside a content folder,
    /// and the queue is not running. Then the person confirms, seeing the name and the size; what this program did not send
    /// (decision of 12/12/2026: it may be removed too) gets a stronger warning, since the PC may have no copy.
    /// </summary>
    private async Task RemoveAsync(LibraryRow row)
    {
        if (_session is not { } session) return;
        if (_queueRunning()) { Status = Strings.Console_QueueRunning; return; }
        var paths = row.Item.Paths;
        if (row.Item.IsFolder || paths.Count == 0 || !paths.All(LibraryReader.IsRemovableFile))
        {
            Status = Strings.Library_NotRemovable;
            return;
        }
        var ours = paths.All(_registry.IsOurs);
        if (!_dialogs.Confirm(string.Format(Format.PtBr, ours ? Strings.Library_RemoveQuestion : Strings.Library_RemoveForeignQuestion, row.Name, row.SizeText))) return;

        try
        {
            foreach (var path in paths)
            {
                await session.Web.DeleteAsync(path, CancellationToken.None);
                _registry.Remove(path);
            }
            // The cover that went with it: when this program sent it too, or when the item itself was not ours (the warning says so).
            foreach (var extra in row.Item.Extras.Where(e => (!ours || _registry.IsOurs(e)) && LibraryReader.IsRemovableFile(e)))
            {
                await session.Web.DeleteAsync(extra, CancellationToken.None);
                _registry.Remove(extra);
            }
        }
        catch (Exception e) when (e is WebManUnreachableException or HttpRequestException or IOException)
        {
            Status = Strings.Library_RemoveFailed;
            return;
        }
        await LoadAsync();
        // Packages and themes are not in webMAN's game list; a removed disc image stays there until the list is remade.
        if (row.Item.Kind is LibraryKind.Package or LibraryKind.Theme)
        {
            Status ??= string.Format(Format.PtBr, Strings.Library_Removed, row.Name);
            return;
        }
        Status = string.Format(Format.PtBr, Strings.Library_RefreshingList, row.Name);
        var done = Strings.Library_Removed;
        try { await session.Web.RefreshAsync(CancellationToken.None); }
        catch (WebManUnreachableException) { done = Strings.Library_RemovedNotRefreshed; }
        if (ReferenceEquals(session, _session)) Status = string.Format(Format.PtBr, done, row.Name);
    }

    /// <summary>Asks for the new name (the extension is not the person's to change) and renames the file and its cover.</summary>
    private async Task RenameAsync(LibraryRow row)
    {
        if (_queueRunning()) { Status = Strings.Console_QueueRunning; return; }
        var stem = LibraryRename.Stem(row.Item);
        if (_dialogs.AskText(string.Format(Format.PtBr, Strings.Library_RenameAsk, row.Item.Name), stem, LibraryRename.MaxNameLength) is not { } typed) return;
        var plan = LibraryRename.Rename(row.Item, typed);
        if (plan.Problem == RenameProblem.SameName) return;
        await ApplyAsync(row, plan, Strings.Library_Renamed);
    }

    /// <summary>Moves a disc image to the folder of another kind of game (for the one that went to the wrong place).</summary>
    private async Task MoveAsync(LibraryRow row)
    {
        if (_queueRunning()) { Status = Strings.Console_QueueRunning; return; }
        var targets = LibraryRename.MoveTargets(row.Item);
        if (targets.Count == 0) return;
        if (_dialogs.Choose(string.Format(Format.PtBr, Strings.Library_MoveAsk, row.Item.Name), targets.Select(KindName).ToList()) is not { } i) return;
        await ApplyAsync(row, LibraryRename.Move(row.Item, targets[i]), Strings.Library_Moved);
    }

    private async Task ApplyAsync(LibraryRow row, RenamePlan plan, string doneText)
    {
        if (_session is not { } session || _openFtp is null) return;
        if (plan.Problem != RenameProblem.None)
        {
            Status = plan.Problem == RenameProblem.BadName ? Strings.Library_RenameBadName : Strings.Library_NotRemovable;
            return;
        }
        try
        {
            await using var ftp = _openFtp(session);
            foreach (var (from, to) in await LibraryRename.ApplyAsync(ftp, plan))
            {
                _registry.Rename(from, to);   // what was ours stays ours under the new name
            }
        }
        catch (RenameConflictException)
        {
            Status = Strings.Library_RenameConflict;
            return;
        }
        catch (Exception e) when (e is IOException or WebManUnreachableException or PS3Kit.Core.Transfer.FtpLoginException or TimeoutException)
        {
            Status = e is PS3Kit.Core.Transfer.FtpLoginException ? Strings.PartFailure_FtpLogin : Strings.Library_RenameFailed;
            return;
        }
        var name = plan.Pairs[0].To[(plan.Pairs[0].To.LastIndexOf('/') + 1)..];
        await LoadAsync();
        Status ??= string.Format(Format.PtBr, doneText, name);
    }

    private static string KindName(LibraryKind kind) => kind switch
    {
        LibraryKind.Game => Strings.Library_Games,
        LibraryKind.GameFolder => Strings.Library_GameFolders,
        LibraryKind.Ps3Iso => Strings.Library_Ps3Iso,
        LibraryKind.Ps2Iso => Strings.Library_Ps2Iso,
        LibraryKind.Ps1Iso => Strings.Library_Ps1Iso,
        LibraryKind.PspIso => Strings.Library_PspIso,
        LibraryKind.DvdIso => Strings.Library_Dvd,
        LibraryKind.BluRayIso => Strings.Library_BluRay,
        LibraryKind.Package => Strings.Library_Packages,
        LibraryKind.Rom => Strings.Library_Roms,
        _ => Strings.Library_Themes,
    };
}
