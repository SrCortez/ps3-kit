using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;

namespace PS3Kit.App.ViewModels;

/// <summary>One file of the queue (one part of a game) and where it stands.</summary>
public sealed partial class PartRow(QueueItem item) : ObservableObject
{
    public QueueItem Item => item;

    /// <summary>What a screen reader says for the line.</summary>
    public override string ToString() => Name;

    public string Name => string.Format(Format.PtBr, Strings.Queue_PartLine, item.Part, Path.GetFileName(item.LocalPath), Format.Size(item.SizeBytes));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(IsProblem))]
    public partial PartState State { get; set; } = PartState.Waiting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    public partial string? Reason { get; set; }

    public bool IsProblem => State is PartState.Failed or PartState.Skipped;

    /// <summary>The part has a result (of any kind) and will not be worked on again in this run.</summary>
    public static bool HasEnded(PartState s) => s is PartState.Done or PartState.Unconfirmed or PartState.Failed or PartState.Skipped;

    public string StateText => Reason is { Length: > 0 } r && IsProblem
        ? string.Format(Format.PtBr, Strings.Queue_StateWithReason, StateName(State), r)
        : StateName(State);

    internal static string StateName(PartState s) => s switch
    {
        PartState.Waiting => Strings.State_Waiting,
        PartState.Sending => Strings.State_Sending,
        PartState.Installing => Strings.State_Installing,
        PartState.Done => Strings.State_Done,
        PartState.Unconfirmed => Strings.State_Unconfirmed,
        PartState.Skipped => Strings.State_Skipped,
        _ => Strings.State_Failed,
    };
}

/// <summary>One game (or theme, or ISO) of the queue, with its parts in order.</summary>
public sealed partial class GameRow(string key, string title, ItemKind kind) : ObservableObject
{
    /// <summary>What a screen reader says for the line.</summary>
    public override string ToString() => title;

    /// <summary>The game ids read from the headers of its packages (a game sent in parts can have more than one).</summary>
    public IReadOnlyList<string> TitleIds { get; init; } = [];

    /// <summary>A remark under the title, such as "o PS3 já tem conteúdo deste jogo"; null when there is nothing to say.</summary>
    [ObservableProperty] public partial string? Note { get; set; }

    /// <summary>What the package headers say it is; Unknown for themes, ISOs and headers without the field.</summary>
    public PkgFamily Family { get; init; }

    /// <summary>Names of the files that are smaller than their own header declares (a copy or download cut short).</summary>
    public IReadOnlyList<string> Truncated { get; init; } = [];

    public string? TruncatedText => Truncated.Count == 0 ? null
        : string.Format(Format.PtBr, Strings.Queue_Truncated, string.Join(", ", Truncated));

    public string Key => key;
    public string Title => title;

    public string KindText
    {
        get
        {
            var what = kind switch
            {
                ItemKind.Theme => Strings.Kind_Theme,
                ItemKind.Ps3Iso => Strings.Kind_Iso,
                ItemKind.Ps1Iso => Strings.Kind_Ps1,
                ItemKind.Ps2Iso => Strings.Kind_Ps2,
                ItemKind.PspIso => Strings.Kind_Psp,
                ItemKind.DvdIso => Strings.Kind_Dvd,
                ItemKind.BluRayIso => Strings.Kind_BluRay,
                ItemKind.GameFolder => Strings.Kind_GameFolder,
                ItemKind.Rom => Strings.Kind_Rom,
                _ => Family switch
                {
                    PkgFamily.GameOrApp => Strings.Family_GameOrApp,
                    PkgFamily.GameData => Strings.Family_GameData,
                    PkgFamily.Theme => Strings.Family_Theme,
                    PkgFamily.Ps1 => Strings.Family_Ps1,
                    PkgFamily.Ps2 => Strings.Family_Ps2,
                    PkgFamily.Psp => Strings.Family_Psp,
                    PkgFamily.License => Strings.Family_License,
                    _ => Strings.Kind_Package,
                },
            };
            return TitleIds.Count == 0 ? what : string.Format(Format.PtBr, Strings.Queue_KindWithId, what, string.Join(", ", TitleIds));
        }
    }

    public ObservableCollection<PartRow> Parts { get; } = [];
}
