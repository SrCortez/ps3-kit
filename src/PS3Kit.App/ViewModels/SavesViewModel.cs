using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.Saves;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>One save on the PS3, as the "Saves" screen shows it.</summary>
public sealed partial class SaveRow(SaveInfo save, Func<SaveRow, Task> backup, Func<bool> canAct) : ObservableObject
{
    public SaveInfo Save => save;

    public override string ToString() => Name;
    public string Name => save.Title is { Length: > 0 } t ? (save.Detail is { Length: > 0 } d ? t + " — " + d : t) : save.Dir;
    public string Where => string.Format(Format.PtBr, Strings.Saves_Where, save.User, save.Dir);
    public string DateText => save.Modified is { } m ? m.ToString("dd/MM/yyyy HH:mm", Format.PtBr) : "";
    public string? LockNote => save.CopyProtected == true ? Strings.Saves_CopyLock : null;

    /// <summary>The save's picture, when the console had one; it arrives after the list is on the screen.</summary>
    [ObservableProperty] public partial byte[]? Icon { get; set; }

    [RelayCommand(CanExecute = nameof(CanBackup))]
    private Task BackupAsync() => backup(this);

    private bool CanBackup() => canAct();
}

/// <summary>
/// The "Saves" screen: the saves of each user of the console, "Guardar no PC" (one zip per save) and "Devolver ao PS3" (to the
/// same folder of the same user, asking before writing over a save that is there). Nothing outside the saves folder is touched.
/// </summary>
public sealed partial class SavesViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly Func<Ps3Session, ISaveFiles>? _openFiles;
    private readonly Func<bool> _queueRunning;
    private readonly Func<DateTime> _now;
    private Ps3Session? _session;

    /// <param name="openFiles">Null where there is no console to copy from (the demo).</param>
    public SavesViewModel(IDialogService dialogs, IShellService shell, Func<Ps3Session, ISaveFiles>? openFiles, string folder,
        Func<bool> queueRunning, Func<DateTime>? now = null)
    {
        _dialogs = dialogs;
        _shell = shell;
        _openFiles = openFiles;
        Folder = folder;
        _queueRunning = queueRunning;
        _now = now ?? (() => DateTime.Now);
    }

    public event Action? BackRequested;

    /// <summary>Where the zips go on this computer.</summary>
    public string Folder { get; }

    public ObservableCollection<SaveRow> Rows { get; } = [];

    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(LoadCommand))]
    public partial bool IsBusy { get; private set; }

    /// <summary>A save is going to or coming from the PS3: turning it off, closing or starting the queue now would cut the copy.</summary>
    [ObservableProperty] public partial bool IsCopying { get; private set; }

    private CancellationTokenSource? _iconsStop;

    /// <summary>The fetching of the pictures started by the last load; the tests wait on it.</summary>
    internal Task Icons { get; private set; } = Task.CompletedTask;

    /// <summary>Stops asking for pictures: the screen left, or a copy is about to use the connection.</summary>
    public void Leave()
    {
        _iconsStop?.Cancel();
        _iconsStop = null;
    }

    /// <summary>One picture at a time, on one connection; the first network failure ends it (the list is already usable).</summary>
    private async Task FillIconsAsync(Ps3Session session, IReadOnlyList<SaveRow> rows, CancellationToken ct)
    {
        if (_openFiles is null || rows.Count == 0) return;
        try
        {
            await using var files = _openFiles(session);
            foreach (var row in rows)
            {
                if (ct.IsCancellationRequested) return;
                row.Icon = await SaveStore.IconAsync(files, row.Save, ct);
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or TimeoutException or System.Net.Sockets.SocketException
            or WebManUnreachableException or FtpLoginException)
        {
            // No pictures: the names are enough to work with.
        }
    }

    private bool CanAct() => !IsBusy && !_queueRunning() && _openFiles is not null;

    public void Attach(Ps3Session session)
    {
        Leave();
        _session = session;
        Title = string.Format(Format.PtBr, Strings.Saves_Title, session.Ip);
        Rows.Clear();
        Status = null;
    }

    public void QueueStateChanged() => Refresh();

    private void Refresh()
    {
        RestoreCommand.NotifyCanExecuteChanged();
        foreach (var row in Rows) row.BackupCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    [RelayCommand]
    private void OpenFolder()
    {
        Directory.CreateDirectory(Folder);
        _shell.OpenFolder(Folder);
    }

    private bool CanLoad() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLoad))]
    public async Task LoadAsync()
    {
        if (_session is not { } session) return;
        Leave();
        IsBusy = true;
        Status = Strings.Saves_Loading;
        try
        {
            var rows = new List<SaveRow>();
            foreach (var user in await SaveStore.UsersAsync(session.Web, CancellationToken.None))
                foreach (var save in await SaveStore.ListAsync(session.Web, user, CancellationToken.None))
                    rows.Add(new SaveRow(save, BackupAsync, CanAct));
            Rows.Clear();
            foreach (var row in rows) Rows.Add(row);
            Status = rows.Count == 0 ? Strings.Saves_Empty : _openFiles is null ? Strings.Saves_Demo : null;
            _iconsStop = new CancellationTokenSource();
            Icons = FillIconsAsync(session, rows, _iconsStop.Token);
        }
        catch (WebManUnreachableException)
        {
            Status = Strings.Library_NoAnswer;
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private async Task BackupAsync(SaveRow row)
    {
        if (_session is not { } session || _openFiles is null) return;
        if (_queueRunning()) { Status = Strings.Console_QueueRunning; return; }
        Leave();
        await Icons;
        IsBusy = IsCopying = true;
        Refresh();
        Status = string.Format(Format.PtBr, Strings.Saves_BackingUp, row.Name);
        try
        {
            await using var files = _openFiles(session);
            var path = await SaveStore.BackupAsync(session.Web, files, row.Save, Path.Combine(Folder, row.Save.User), _now(), CancellationToken.None);
            Status = string.Format(Format.PtBr, Strings.Saves_BackedUp, row.Name, Path.GetFileName(path));
        }
        catch (Exception e) when (IsExpected(e))
        {
            Status = string.Format(Format.PtBr, Strings.Saves_BackupFailed, Reason(e));
        }
        finally
        {
            IsBusy = IsCopying = false;
            Refresh();
        }
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task RestoreAsync()
    {
        if (_session is not { } session || _openFiles is null) return;
        if (_dialogs.PickSaveZip(Folder) is not { } zip) return;
        Leave();
        await Icons;
        IsBusy = IsCopying = true;
        Refresh();
        var writing = false;   // until the copy starts, a failure has left the console as it was
        try
        {
            var backup = await Task.Run(() => SaveStore.ReadBackup(zip));
            var name = backup.Manifest.Title is { Length: > 0 } t ? t : backup.Manifest.Dir;
            var users = await SaveStore.UsersAsync(session.Web, CancellationToken.None);
            if (!users.Contains(backup.Manifest.User))
            {
                Status = string.Format(Format.PtBr, Strings.Saves_NoSuchUser, backup.Manifest.User);
                return;
            }
            var existing = await SaveStore.ExistingAsync(session.Web, backup, CancellationToken.None);
            var question = existing is null
                ? string.Format(Format.PtBr, Strings.Saves_RestoreQuestion, name, backup.Manifest.User, backup.Manifest.SavedAt)
                : string.Format(Format.PtBr, Strings.Saves_OverwriteQuestion, name, DateOrUnknown(existing.Modified), backup.Manifest.SavedAt,
                    DateOrUnknown(backup.Manifest.ConsoleDate));
            if (!_dialogs.Confirm(question)) { Status = null; return; }

            Status = string.Format(Format.PtBr, Strings.Saves_Restoring, name);
            writing = true;
            await using (var files = _openFiles(session))
                await SaveStore.RestoreAsync(files, backup, CancellationToken.None);
            IsBusy = IsCopying = false;
            await LoadAsync();
            Status = string.Format(Format.PtBr, Strings.Saves_Restored, name);
        }
        catch (Exception e) when (IsExpected(e))
        {
            Status = string.Format(Format.PtBr, writing ? Strings.Saves_RestoreFailed : Strings.Saves_RestoreRefused, Reason(e));
        }
        finally
        {
            IsBusy = IsCopying = false;
            Refresh();
        }
    }

    private static string DateOrUnknown(DateTime? date) => date is { } d ? d.ToString("dd/MM/yyyy HH:mm", Format.PtBr) : Strings.Saves_DateUnknown;

    private static bool IsExpected(Exception e) =>
        e is SaveFormatException or IOException or FtpLoginException or WebManUnreachableException or UnauthorizedAccessException;

    private static string Reason(Exception e) => e switch
    {
        FtpLoginException => Strings.PartFailure_FtpLogin,
        WebManUnreachableException => Strings.Saves_Ps3Silent,
        SaveFormatException => e.Message + ".",
        _ => Strings.Saves_CopyFailed,
    };
}
