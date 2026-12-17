using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.Library;
using PS3Kit.Core.Programs;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>One program of the list, as the "Programas" screen shows it.</summary>
public sealed partial class ProgramRow : ObservableObject
{
    private readonly ProgramsViewModel _owner;

    public ProgramRow(Ps3Program program, ProgramsViewModel owner)
    {
        Program = program;
        _owner = owner;
    }

    public Ps3Program Program { get; }
    public string Name => Program.Name;

    public override string ToString() => Program.Name;
    public string Purpose => Program.Purpose;
    public string Credit => string.Format(Format.PtBr, Strings.Programs_Credit, Program.Author, Program.License);
    public bool CanDownload => Program.CanDownload;
    public string PageOnlyNote => Program.CanDownload ? "" : Strings.Programs_PageOnly;

    [ObservableProperty] public partial string InstalledText { get; set; } = Strings.Programs_InstalledUnknown;
    [ObservableProperty] public partial string AvailableText { get; set; } = "";
    [ObservableProperty] public partial string? Status { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand), nameof(AlreadyHaveCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }

    private bool CanAct() => !IsBusy;
    private bool CanDownloadNow() => CanDownload && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanDownloadNow))]
    private Task DownloadAsync() => _owner.DownloadAsync(this);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private void AlreadyHave() => _owner.AlreadyHave(this);

    [RelayCommand]
    private void OpenPage() => _owner.OpenPage(this);
}

/// <summary>
/// The "Programas para o seu PS3" screen. Nothing touches the internet without a click: "Ver versões" asks the author's page,
/// "Baixar e instalar" downloads, checks size and sum and puts the file in the queue. "Já baixei" works with no internet.
/// </summary>
public sealed partial class ProgramsViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly IProgramSource? _source;
    private readonly string _folder;
    private readonly Func<IReadOnlyList<string>, bool> _addToQueue;
    private Ps3Session? _session;

    /// <param name="addToQueue">Returns false when the queue takes nothing now (it is running).</param>
    /// <param name="source">Null where the program must never touch the internet (the demo): only the page and "já baixei" work.</param>
    public ProgramsViewModel(IDialogService dialogs, IShellService shell, IProgramSource? source, string downloadFolder, Func<IReadOnlyList<string>, bool> addToQueue)
    {
        _dialogs = dialogs;
        _shell = shell;
        _source = source;
        _folder = downloadFolder;
        _addToQueue = addToQueue;
        foreach (var p in ProgramCatalog.All) Rows.Add(new ProgramRow(p, this));
    }

    public event Action? BackRequested;
    /// <summary>A file went to the queue: the window shows the queue.</summary>
    public event Action? QueueRequested;

    public ObservableCollection<ProgramRow> Rows { get; } = [];

    [ObservableProperty] public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckVersionsCommand))]
    public partial bool IsChecking { get; private set; }

    public void Attach(Ps3Session session)
    {
        _session = session;
        Status = null;
        foreach (var row in Rows)
        {
            row.InstalledText = row.Program.IsWebMan
                ? string.Format(Format.PtBr, Strings.Programs_Installed, session.Info.Version)
                : Strings.Programs_InstalledUnknown;
            row.AvailableText = "";
            row.Status = null;
        }
    }

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    /// <summary>What the console has installed, for the programs whose folder is known. Only reads.</summary>
    public async Task ReadInstalledAsync()
    {
        if (_session is not { } session) return;
        foreach (var row in Rows.Where(r => r.Program.GameFolder is not null))
        {
            try
            {
                var fields = PageParser.Sfo(await session.Web.GetAsync($"/view.ps3{LibraryReader.GameRoot}{row.Program.GameFolder}/PARAM.SFO", CancellationToken.None));
                var version = fields.TryGetValue("APP_VER", out var a) && a.Length > 0 ? a : fields.TryGetValue("VERSION", out var v) ? v : null;
                row.InstalledText = version is { Length: > 0 }
                    ? string.Format(Format.PtBr, Strings.Programs_Installed, version)
                    : Strings.Programs_NotInstalled;
            }
            catch (WebManUnreachableException e)
            {
                row.InstalledText = e.StatusCode is not null ? Strings.Programs_NotInstalled : Strings.Programs_InstalledUnknown;
            }
        }
    }

    private bool CanCheck() => _source is not null && !IsChecking;

    /// <summary>Asks each author's page once (several programs share one page).</summary>
    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckVersionsAsync()
    {
        if (_source is null) return;
        IsChecking = true;
        Status = Strings.Programs_Checking;
        string? problem = null;
        try
        {
            foreach (var row in Rows.Where(r => r.CanDownload))
            {
                try
                {
                    var release = await _source.LatestAsync(row.Program, CancellationToken.None);
                    row.AvailableText = AvailableLine(release);
                }
                catch (ReleaseLookupException e)
                {
                    row.AvailableText = "";
                    problem = ProblemText(e.Problem);
                    if (e.Problem is ReleaseProblem.Offline or ReleaseProblem.RateLimited) break;   // asking the others would fail the same way
                }
            }
        }
        finally
        {
            IsChecking = false;
            Status = problem;
        }
    }

    private static string AvailableLine(ProgramRelease r) => r.Published is { } d
        ? string.Format(Format.PtBr, Strings.Programs_AvailableDated, r.Version, d.ToLocalTime(), Format.Size(r.Size))
        : string.Format(Format.PtBr, Strings.Programs_Available, r.Version, Format.Size(r.Size));

    private static string ProblemText(ReleaseProblem problem) => problem switch
    {
        ReleaseProblem.RateLimited => Strings.Programs_RateLimited,
        ReleaseProblem.Offline => Strings.Programs_Offline,
        ReleaseProblem.NotFound => Strings.Programs_NotFound,
        _ => Strings.Programs_NoFile,
    };

    internal async Task DownloadAsync(ProgramRow row)
    {
        if (_source is null || !row.CanDownload) return;
        if (row.Program.Caution is { } caution && !_dialogs.Confirm(caution + Environment.NewLine + Environment.NewLine + Strings.Programs_CautionQuestion)) return;
        row.IsBusy = true;
        row.Progress = 0;
        row.Status = Strings.Programs_Downloading;
        try
        {
            var release = await _source.LatestAsync(row.Program, CancellationToken.None);
            row.AvailableText = AvailableLine(release);
            var path = await _source.DownloadAsync(release, _folder, new Progress<double>(p => row.Progress = p), CancellationToken.None);
            if (!_addToQueue([path]))
            {
                row.Status = string.Format(Format.PtBr, Strings.Queue_TakesNothingNow, release.FileName);
                return;
            }
            row.Status = string.Format(Format.PtBr, Strings.Programs_Queued, release.FileName);
            QueueRequested?.Invoke();
        }
        catch (ReleaseLookupException e)
        {
            row.Status = ProblemText(e.Problem);
        }
        catch (DownloadMismatchException e)
        {
            row.Status = string.Format(Format.PtBr, Strings.Programs_Mismatch, e.Message);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            row.Status = Strings.Programs_DownloadFailed;
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    /// <summary>"Já baixei, instalar": the person picks the file; it goes to the queue like any other. No internet involved.</summary>
    internal void AlreadyHave(ProgramRow row)
    {
        var files = _dialogs.PickFiles(Strings.Programs_PickTitle);
        if (files.Count == 0) return;
        // The file comes from the person, not from the author's page: when its name is not the one this program is published
        // under, they are asked before it goes to the queue (a slip of the hand in the file window is the usual cause).
        var odd = files.Select(Path.GetFileName).Where(n => n is not null && !LooksLike(row.Program, n)).ToList();
        if (odd.Count > 0 && !_dialogs.Confirm(string.Format(Format.PtBr, Strings.Programs_PickOdd, string.Join(", ", odd), row.Name))) return;
        if (!_addToQueue(files)) { row.Status = Strings.Programs_PickedNotTaken; return; }
        row.Status = Strings.Programs_PickedQueued;
        QueueRequested?.Invoke();
    }

    /// <summary>The name the author publishes the program under; for a program with no known name, any package.</summary>
    internal static bool LooksLike(Ps3Program program, string fileName) =>
        program.AssetPattern is not null ? program.Matches(fileName) : fileName.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase);

    internal void OpenPage(ProgramRow row) => _shell.OpenPage(row.Program.ReleasesPage);
}
