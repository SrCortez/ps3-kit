using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;

namespace PS3Kit.App.ViewModels;

/// <summary>The window: which screen is shown (Conectar, Fila, Resumo), the header links, and the question when closing mid-queue.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;

    public MainViewModel(ConnectViewModel connect, QueueViewModel queue, IDialogService dialogs, ConsoleViewModel? console = null,
        LibraryViewModel? library = null, ProgramsViewModel? programs = null,
        SavesViewModel? saves = null, ToolsViewModel? tools = null, ThemesViewModel? themes = null, UpdateViewModel? update = null)
    {
        Update = update;
        Themes = themes;
        if (themes is not null)
        {
            themes.BackRequested += () => Current = Queue!;
            themes.QueueRequested += () => Current = Queue!;
        }
        Tools = tools;
        if (tools is not null) tools.BackRequested += () => Current = Queue!;
        Saves = saves;
        if (saves is not null) saves.BackRequested += () => Current = Queue!;
        Programs = programs;
        if (programs is not null)
        {
            programs.BackRequested += () => Current = Queue!;
            programs.QueueRequested += () => Current = Queue!;
        }
        Library = library;
        if (library is not null) library.BackRequested += () => Current = Queue!;
        Console = console;
        if (console is not null) console.BackRequested += () => Current = Queue!;
        if (saves is not null)
        {
            queue.SaveCopying = () => saves.IsCopying;
            if (console is not null) console.SaveCopying = () => saves.IsCopying;
            saves.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SavesViewModel.IsCopying)) return;
                queue.SaveCopyChanged();
                console?.QueueStateChanged();
            };
        }
        Connect = connect;
        Queue = queue;
        _dialogs = dialogs;
        Current = connect;
        connect.Connected += session =>
        {
            queue.Attach(session);
            console?.Attach(session);
            library?.Attach(session);
            programs?.Attach(session);
            saves?.Attach(session);
            tools?.Attach(session);
            _connected = true;
            Current = queue;
        };
        queue.Finished += summary =>
        {
            summary.BackRequested += () => Current = queue;
            Current = summary;
        };
        queue.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(QueueViewModel.IsRunning)) return;
            ChangePs3Command.NotifyCanExecuteChanged();
            console?.QueueStateChanged();
            library?.QueueStateChanged();
            saves?.QueueStateChanged();
        };
    }

    private bool _connected;

    /// <summary>The "there is a newer PS3 Kit" strip; null in a setup that has none.</summary>
    public UpdateViewModel? Update { get; }

    /// <summary>The "Console" screen; null in a setup that has none (tests of the other screens).</summary>
    public ConsoleViewModel? Console { get; }

    private bool CanShowConsole() => Console is not null && _connected && !ReferenceEquals(Current, Connect) && !ReferenceEquals(Current, Console);

    /// <summary>The console's own screen. Reachable with the queue running (to watch the temperature); its buttons are then off.</summary>
    [RelayCommand(CanExecute = nameof(CanShowConsole))]
    private void ShowConsole() => Current = Console!;

    /// <summary>The "Biblioteca" screen; null in a setup that has none.</summary>
    public LibraryViewModel? Library { get; }

    private bool CanShowLibrary() => Library is not null && _connected && !ReferenceEquals(Current, Connect) && !ReferenceEquals(Current, Library);

    [RelayCommand(CanExecute = nameof(CanShowLibrary))]
    private void ShowLibrary() => Current = Library!;

    /// <summary>The "Programas" screen; null in a setup that has none.</summary>
    public ProgramsViewModel? Programs { get; }

    private bool CanShowPrograms() => Programs is not null && _connected && !ReferenceEquals(Current, Connect) && !ReferenceEquals(Current, Programs);

    [RelayCommand(CanExecute = nameof(CanShowPrograms))]
    private void ShowPrograms() => Current = Programs!;

    /// <summary>The "Saves" screen; null in a setup that has none.</summary>
    public SavesViewModel? Saves { get; }

    private bool CanShowSaves() => Saves is not null && _connected && !ReferenceEquals(Current, Connect) && !ReferenceEquals(Current, Saves);

    [RelayCommand(CanExecute = nameof(CanShowSaves))]
    private void ShowSaves() => Current = Saves!;

    /// <summary>The "Ferramentas" screen; null in a setup that has none.</summary>
    public ToolsViewModel? Tools { get; }

    private bool CanShowTools() => Tools is not null && _connected && !ReferenceEquals(Current, Connect) && !ReferenceEquals(Current, Tools);

    [RelayCommand(CanExecute = nameof(CanShowTools))]
    private void ShowTools() => Current = Tools!;

    /// <summary>The "Temas" screen; null in a setup that has none.</summary>
    public ThemesViewModel? Themes { get; }

    private bool CanShowThemes() => Themes is not null && _connected && !ReferenceEquals(Current, Connect) && !ReferenceEquals(Current, Themes);

    [RelayCommand(CanExecute = nameof(CanShowThemes))]
    private void ShowThemes() => Current = Themes!;

    public ConnectViewModel Connect { get; }
    public QueueViewModel Queue { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangePs3Command), nameof(ShowConsoleCommand), nameof(ShowLibraryCommand), nameof(ShowProgramsCommand), nameof(ShowSavesCommand), nameof(ShowToolsCommand), nameof(ShowThemesCommand))]
    public partial object Current { get; private set; }

    /// <summary>
    /// True when the window may close. With the queue running the user is asked first; "Sim" stops the queue (the part being sent
    /// is resumed next time, the PS3 finishes an install already started by itself). A save being copied and a disc image being
    /// written ask too: those do not go on later.
    /// </summary>
    public bool ConfirmClose()
    {
        if (Queue.IsRunning && !_dialogs.Confirm(Strings.Close_QueueActive)) return false;
        if (Saves is { IsCopying: true } && !_dialogs.Confirm(Strings.Close_SaveCopying)) return false;
        if (Tools is { IsWriting: true } && !_dialogs.Confirm(Strings.Close_ToolWriting)) return false;
        Queue.Cancel();
        Tools?.StopWriting();
        return true;
    }

    [RelayCommand]
    private void ShowFaq() => _dialogs.ShowFaq();

    [RelayCommand]
    private void ShowAbout() => _dialogs.ShowAbout();

    private bool CanChangePs3() => !Queue.IsRunning && !ReferenceEquals(Current, Connect);

    /// <summary>Back to the "Conectar" screen (not while the queue runs).</summary>
    [RelayCommand(CanExecute = nameof(CanChangePs3))]
    private void ChangePs3() => Current = Connect;
}
