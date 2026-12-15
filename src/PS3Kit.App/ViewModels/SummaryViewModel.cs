using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PS3Kit.App.ViewModels;

/// <summary>A game that failed, with the reason.</summary>
public sealed record FailedRow(string Title, string Reason)
{
    public override string ToString() => Title + ": " + Reason;
}

/// <summary>A game that stood still and was skipped: the question and its answer.</summary>
public sealed partial class SkippedRow(string question, Action requeue) : ObservableObject
{
    public string Question => question;

    public override string ToString() => question;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(YesCommand), nameof(NoCommand))]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial string? Answer { get; private set; }

    public bool IsOpen => Answer is null;

    [RelayCommand(CanExecute = nameof(IsOpen))]
    private void Yes()
    {
        requeue();
        Answer = Strings.Summary_Requeued;
    }

    [RelayCommand(CanExecute = nameof(IsOpen))]
    private void No() => Answer = Strings.Summary_LeftOut;
}

/// <summary>A game that can be opened on the TV right away. <paramref name="play"/> returns what to tell the person (null = they said no).</summary>
/// <param name="label">Button text when it is not "Iniciar {title}" (a theme is applied, not started).</param>
public sealed partial class PlayRow(string title, Func<Task<string?>> play, string? label = null) : ObservableObject
{
    public string Text => label ?? string.Format(Format.PtBr, Strings.Summary_Play, title);

    public override string ToString() => Text;

    [ObservableProperty] public partial string? Result { get; private set; }

    [RelayCommand]
    private async Task PlayAsync() => Result = await play() ?? Result;
}

/// <summary>The "Resumo" screen: what went in, what failed and why, and the question for each skipped game.</summary>
public sealed partial class SummaryViewModel(IReadOnlyList<string> done, IReadOnlyList<FailedRow> failed, IReadOnlyList<SkippedRow> skipped,
    IReadOnlyList<string>? unconfirmed = null) : ObservableObject
{
    /// <summary>Sent and asked to install, but nothing proved the install happened: the person checks on the PS3.</summary>
    public IReadOnlyList<string> Unconfirmed { get; } = unconfirmed ?? [];
    public bool HasUnconfirmed => Unconfirmed.Count > 0;
    public string UnconfirmedTitle => string.Format(Format.PtBr, Strings.Summary_UnconfirmedTitle, Unconfirmed.Count);

    /// <summary>Games sent in this run that the PS3 can open now.</summary>
    public IReadOnlyList<PlayRow> Playable { get; private set; } = [];
    public bool HasPlayable => Playable.Count > 0;

    public void SetPlayable(IReadOnlyList<PlayRow> rows)
    {
        Playable = rows;
        OnPropertyChanged(nameof(Playable));
        OnPropertyChanged(nameof(HasPlayable));
    }

    public IReadOnlyList<string> Done => done;
    public IReadOnlyList<FailedRow> Failed => failed;
    public IReadOnlyList<SkippedRow> Skipped => skipped;

    public bool HasDone => done.Count > 0;
    public bool HasFailed => failed.Count > 0;
    public bool HasSkipped => skipped.Count > 0;

    public string DoneTitle => string.Format(Format.PtBr, Strings.Summary_DoneTitle, done.Count);
    public string FailedTitle => string.Format(Format.PtBr, Strings.Summary_FailedTitle, failed.Count);

    /// <summary>One line with the counts, for the notice beside the clock.</summary>
    public string Short => string.Format(Format.PtBr, Strings.Tray_QueueDoneText, done.Count, Unconfirmed.Count, failed.Count, skipped.Count);

    /// <summary>The footer says the list was refreshed only when something went in; with nothing done it says so.</summary>
    public string FooterText => HasDone || HasUnconfirmed ? Strings.Summary_RefreshNote : Strings.Summary_NothingDone;

    /// <summary>"Voltar para a fila": the main screen goes back to the queue.</summary>
    public event Action? BackRequested;

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();
}
