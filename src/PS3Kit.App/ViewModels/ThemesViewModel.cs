using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.Programs;
using PS3Kit.Core.Themes;

namespace PS3Kit.App.ViewModels;

/// <summary>One theme of the catalogue, as the "Temas" screen shows it.</summary>
public sealed partial class ThemeRow : ObservableObject
{
    private readonly ThemesViewModel _owner;

    public ThemeRow(ThemeEntry theme, ThemesViewModel owner)
    {
        Theme = theme;
        _owner = owner;
    }

    public ThemeEntry Theme { get; }
    public string Name => Theme.Name;

    public override string ToString() => Theme.Name;

    /// <summary>"Cidade · 855 KB": the genre, when the catalogue gives one, and the size of the download.</summary>
    public string Details => string.Join(" · ", new[] { Theme.Genre, Format.Size(Theme.Size) }.Where(s => s.Length > 0));
    public string Comment => Theme.Comment;

    public string Credit
    {
        get
        {
            var author = Theme.Author.Length > 0 ? Theme.Author : Strings.Themes_Unknown;
            var license = Theme.License.Length > 0 ? Theme.License : Strings.Themes_Unknown;
            return Theme.Version is { Length: > 0 } v
                ? string.Format(Format.PtBr, Strings.Themes_CreditVersion, author, license, v)
                : string.Format(Format.PtBr, Strings.Themes_Credit, author, license);
        }
    }

    public string PreviewName => string.Format(Format.PtBr, Strings.Themes_PreviewName, Theme.Name);
    public bool HasPage => Theme.Page is not null;

    [ObservableProperty] public partial byte[]? Preview { get; set; }
    [ObservableProperty] public partial string? Status { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty] public partial double Progress { get; set; }

    private bool CanSend() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private Task SendAsync() => _owner.SendAsync(this);

    [RelayCommand]
    private void OpenPage() => _owner.OpenPage(this);
}

/// <summary>
/// The "Temas" screen: the PS3 themes of the ThemeLab PS catalogue. The list is read from the site when the screen opens, so a
/// theme published there shows up here with no new version of the program. "Enviar para o PS3" downloads, checks size and sum
/// and puts the file in the queue; the summary then offers to apply it.
/// </summary>
public sealed partial class ThemesViewModel : ObservableObject
{
    private readonly IShellService _shell;
    private readonly IThemeSource? _source;
    private readonly string _folder;
    private readonly Func<string, string, bool> _addToQueue;
    private CancellationTokenSource? _previewsStop;
    private bool _loaded;
    private readonly Action<Exception>? _log;

    /// <param name="addToQueue">Receives the checked file and the name of the theme; returns false when the queue takes nothing now (it is running).</param>
    /// <param name="log">Where the cause of a download that did not finish is written (the error record); the screen shows one plain sentence.</param>
    /// <param name="source">Null where the program must never touch the internet (the demo): the screen says so and lists nothing.</param>
    public ThemesViewModel(IShellService shell, IThemeSource? source, string downloadFolder, Func<string, string, bool> addToQueue,
        Action<Exception>? log = null)
    {
        _log = log;
        _shell = shell;
        _source = source;
        _folder = downloadFolder;
        _addToQueue = addToQueue;
        if (source is null) Status = Strings.Themes_NoSource;
    }

    public event Action? BackRequested;
    /// <summary>A theme went to the queue: the window shows the queue.</summary>
    public event Action? QueueRequested;

    public ObservableCollection<ThemeRow> Rows { get; } = [];

    [ObservableProperty] public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsLoading { get; private set; }

    /// <summary>The previews being fetched after the list; the tests wait for it.</summary>
    internal Task Previews { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    /// <summary>When the screen comes in: reads the catalogue the first time; afterwards the list on screen stays until "Atualizar".</summary>
    public Task OpenedAsync() => _loaded || IsLoading ? Task.CompletedTask : LoadAsync();

    private bool CanRefresh() => _source is not null && !IsLoading;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        if (_source is null || IsLoading) return;
        IsLoading = true;
        Status = Strings.Themes_Loading;
        _previewsStop?.Cancel();
        try
        {
            var list = await _source.ListAsync(Language.Current, CancellationToken.None);
            // A row that is downloading keeps its place and its progress; the others are rebuilt from the catalogue.
            var busy = Rows.Where(r => r.IsBusy).ToDictionary(r => r.Theme.FileName, StringComparer.OrdinalIgnoreCase);
            Rows.Clear();
            foreach (var theme in list) Rows.Add(busy.TryGetValue(theme.FileName, out var kept) && kept.Theme == theme ? kept : new ThemeRow(theme, this));
            _loaded = true;
            Status = Rows.Count == 0 ? Strings.Themes_Empty : null;
            _previewsStop = new CancellationTokenSource();
            Previews = FillPreviewsAsync(_source, [.. Rows], _previewsStop.Token);
        }
        catch (CatalogException e)
        {
            // What was on screen stays there: a catalogue that is down for a moment does not empty the list.
            Status = e.Problem switch
            {
                CatalogProblem.Offline => Strings.Themes_Offline,
                CatalogProblem.NotFound => Strings.Themes_NotFound,
                CatalogProblem.NewerFormat => Strings.Themes_NewerFormat,
                _ => Strings.Themes_Unreadable,
            };
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static async Task FillPreviewsAsync(IThemeSource source, IReadOnlyList<ThemeRow> rows, CancellationToken ct)
    {
        foreach (var row in rows)
        {
            if (ct.IsCancellationRequested) return;
            if (row.Preview is not null) continue;
            try { row.Preview = await source.PreviewAsync(row.Theme, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    internal async Task SendAsync(ThemeRow row)
    {
        if (_source is null) return;
        row.IsBusy = true;
        row.Progress = 0;
        row.Status = Strings.Themes_Downloading;
        try
        {
            var path = await _source.DownloadAsync(row.Theme, _folder, new Progress<double>(p => row.Progress = p), CancellationToken.None);
            if (!_addToQueue(path, row.Theme.Name))   // the queue shows the theme's name, not the file's
            {
                row.Status = string.Format(Format.PtBr, Strings.Queue_TakesNothingNow, row.Theme.Name);
                return;
            }
            row.Status = string.Format(Format.PtBr, Strings.Themes_Queued, row.Theme.Name);
            QueueRequested?.Invoke();
        }
        catch (DownloadMismatchException e)
        {
            row.Status = string.Format(Format.PtBr, Strings.Themes_Mismatch, e.Message);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _log?.Invoke(e);
            row.Status = Strings.Themes_DownloadFailed;
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    internal void OpenPage(ThemeRow row)
    {
        if (row.Theme.Page is { } page) _shell.OpenPage(page.AbsoluteUri);
    }
}
