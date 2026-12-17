using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.Items;
using PS3Kit.Core.Tools;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>
/// The "Ferramentas" screen: "O que é este arquivo?" (reads the beginning of a file of this computer) and "Conferir com o PS3"
/// (is the copy on the console the same as the file here?). Both only read.
/// </summary>
public sealed partial class ToolsViewModel(IDialogService dialogs) : ObservableObject
{
    private Ps3Session? _session;

    public event Action? BackRequested;

    /// <summary>The lines of the card of the last file looked at.</summary>
    public ObservableCollection<string> Card { get; } = [];

    [ObservableProperty] public partial string? CardTitle { get; private set; }
    [ObservableProperty] public partial string? CardProblem { get; private set; }
    [ObservableProperty] public partial string? CompareText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareCommand))]
    public partial bool IsComparing { get; private set; }

    [ObservableProperty] public partial double Progress { get; private set; }

    public void Attach(Ps3Session session)
    {
        _session = session;
        CompareText = null;
    }

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    [RelayCommand]
    private void Describe()
    {
        if (dialogs.PickFiles(Strings.Tools_PickAnyTitle) is not [var path, ..]) return;
        Show(path);
    }

    internal void Show(string path)
    {
        Card.Clear();
        FileCard card;
        try { card = FileCards.Describe(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CardTitle = Path.GetFileName(path);
            CardProblem = Strings.Tools_CannotRead;
            return;
        }
        CardTitle = Path.GetFileName(path);
        Card.Add(string.Format(Format.PtBr, Strings.Tools_KindLine, KindText(card)));
        Card.Add(string.Format(Format.PtBr, Strings.Tools_SizeLine, Format.Size(card.Size), card.Size, card.Modified));
        foreach (var (key, value) in card.Fields)
        {
            if (LabelFor(key) is not { } label) continue;
            Card.Add(label + ": " + (key == "DECLARED_SIZE" && long.TryParse(value, out var n) ? Format.Size(n) : value));
        }
        CardProblem = card.Problem switch
        {
            FileProblem.Truncated => card.Kind == FileKind.Package ? Strings.Tools_Truncated : Strings.Tools_Broken,
            FileProblem.ExtensionDoesNotMatch => Strings.Tools_ExtensionMismatch,
            _ => null,
        };
    }

    private static string KindText(FileCard card) => card.Kind switch
    {
        FileKind.Package => card.Package?.Family switch
        {
            PkgFamily.GameOrApp => Strings.Tools_PkgGame,
            PkgFamily.GameData => Strings.Tools_PkgData,
            PkgFamily.Theme => Strings.Tools_PkgTheme,
            PkgFamily.Ps1 => Strings.Tools_PkgPs1,
            PkgFamily.Ps2 => Strings.Tools_PkgPs2,
            PkgFamily.Psp => Strings.Tools_PkgPsp,
            PkgFamily.License => Strings.Tools_PkgLicense,
            _ => Strings.Tools_Pkg,
        },
        FileKind.Ps3Disc => Strings.Ask_Ps3,
        FileKind.Ps2Disc => Strings.Ask_Ps2,
        FileKind.Ps1Disc => Strings.Ask_Ps1,
        FileKind.PspDisc => Strings.Ask_Psp,
        FileKind.Theme => Strings.Tools_Theme,
        FileKind.Sfo => Strings.Tools_Sfo,
        _ => Strings.Tools_Unknown,
    };

    /// <summary>The fields a person can make sense of; the others stay out of the card.</summary>
    private static string? LabelFor(string key) => key switch
    {
        "TITLE" => Strings.Tools_FieldTitle,
        "SUB_TITLE" => Strings.Tools_FieldSubTitle,
        "TITLE_ID" => Strings.Tools_FieldTitleId,
        "CONTENT_ID" => Strings.Tools_FieldContentId,
        "APP_VER" => Strings.Tools_FieldAppVer,
        "VERSION" => Strings.Tools_FieldVersion,
        "PS3_SYSTEM_VER" => Strings.Tools_FieldSystemVer,
        "CATEGORY" => Strings.Tools_FieldCategory,
        "DECLARED_SIZE" => Strings.Tools_FieldDeclared,
        _ => null,
    };

    [ObservableProperty] public partial string? ExtractText { get; private set; }
    [ObservableProperty] public partial double ExtractProgress { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExtractCommand), nameof(CancelExtractCommand))]
    public partial bool IsExtracting { get; private set; }

    private CancellationTokenSource? _extractStop;

    private bool CanExtract() => !IsExtracting;

    /// <summary>
    /// "Extrair ISO para pasta": the image and a place for the result; it goes to a new folder with the image's name, never
    /// over anything. Needs free space for the whole content. Only reads the image.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExtract))]
    private async Task ExtractAsync()
    {
        if (dialogs.PickFiles(Strings.Tools_PickIsoTitle) is not [var iso, ..]) return;
        // A split image (.iso.0, .iso.1…) is refused here, before asking where to put what will not come out.
        if (System.Text.RegularExpressions.Regex.IsMatch(iso, @"\.iso\.\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractSplit, Path.GetFileName(iso));
            return;
        }
        if (dialogs.PickFolder(Strings.Tools_PickTargetTitle) is not { } where) return;
        var name = Path.GetFileName(iso);
        var target = Path.Combine(where, Path.GetFileNameWithoutExtension(iso));
        IsExtracting = true;
        ExtractProgress = 0;
        _extractStop = new CancellationTokenSource();
        var started = false;
        try
        {
            ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractReading, name);
            var entries = await Task.Run(() => IsoImage.Read(iso, _extractStop.Token), _extractStop.Token);
            var total = IsoImage.TotalBytes(entries);
            if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            {
                ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractTargetExists, target);
                return;
            }
            var free = FreeBytes(where);
            if (free is { } f && f < total + (64L << 20))
            {
                ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractNoSpace, Format.Size(total), Format.Size(f));
                return;
            }
            ExtractText = string.Format(Format.PtBr, Strings.Tools_Extracting, name, entries.Count(e => !e.IsDirectory), Format.Size(total));
            started = true;
            await IsoImage.ExtractAsync(iso, entries, target, new Progress<double>(p => ExtractProgress = p), _extractStop.Token);
            ExtractText = string.Format(Format.PtBr, Strings.Tools_Extracted, name, target);
        }
        catch (OperationCanceledException)
        {
            ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractCancelled, target);
        }
        catch (IsoFormatException e)
        {
            ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractBadImage, name, e.Message) + (started ? " " + string.Format(Format.PtBr, Strings.Tools_ExtractLeftovers, target) : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ExtractText = string.Format(Format.PtBr, Strings.Tools_ExtractFailed, e.Message) + (started ? " " + string.Format(Format.PtBr, Strings.Tools_ExtractLeftovers, target) : "");
        }
        finally
        {
            IsExtracting = false;
            _extractStop = null;
        }
    }

    private bool CanCancelExtract() => IsExtracting;

    [RelayCommand(CanExecute = nameof(CanCancelExtract))]
    private void CancelExtract() => _extractStop?.Cancel();

    [ObservableProperty] public partial string? BuildText { get; private set; }
    [ObservableProperty] public partial double BuildProgress { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BuildCommand), nameof(CancelBuildCommand))]
    public partial bool IsBuilding { get; private set; }

    private CancellationTokenSource? _buildStop;

    private bool CanBuild() => !IsBuilding;

    /// <summary>
    /// "Criar ISO de uma pasta de jogo": the folder that has PS3_GAME inside and a place for the image; the file gets the
    /// game's name and number, never over anything. Only reads the folder.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private async Task BuildAsync()
    {
        if (dialogs.PickFolder(Strings.Tools_PickGameFolderTitle) is not { } game) return;
        IsBuilding = true;
        BuildProgress = 0;
        _buildStop = new CancellationTokenSource();
        string? target = null;
        try
        {
            BuildText = string.Format(Format.PtBr, Strings.Tools_BuildReading, game);
            var layout = await Task.Run(() => Ps3IsoBuilder.Plan(game, _buildStop.Token), _buildStop.Token);
            if (dialogs.PickFolder(Strings.Tools_PickIsoTargetTitle) is not { } where) { BuildText = null; return; }
            target = Path.Combine(where, layout.SuggestedFileName);
            if (File.Exists(target))
            {
                BuildText = string.Format(Format.PtBr, Strings.Tools_BuildTargetExists, target);
                return;
            }
            if (FreeBytes(where) is { } free && free < layout.IsoBytes + (64L << 20))
            {
                BuildText = string.Format(Format.PtBr, Strings.Tools_ExtractNoSpace, Format.Size(layout.IsoBytes), Format.Size(free));
                return;
            }
            BuildText = string.Format(Format.PtBr, Strings.Tools_Building, layout.Title, layout.FileCount, Format.Size(layout.IsoBytes));
            await Ps3IsoBuilder.WriteAsync(layout, target, new Progress<double>(p => BuildProgress = p), _buildStop.Token);
            BuildText = string.Format(Format.PtBr, Strings.Tools_Built, target, Format.Size(layout.IsoBytes))
                + (layout.SkippedUpdateFiles > 0 ? " " + Strings.Tools_BuildSkippedUpdate : "");
        }
        catch (OperationCanceledException)
        {
            BuildText = Strings.Tools_BuildCancelled;
        }
        catch (IsoBuildException e)
        {
            BuildText = e.Problem switch
            {
                IsoBuildProblem.NotAGameFolder => string.Format(Format.PtBr, Strings.Tools_BuildNotAGame, game),
                IsoBuildProblem.NameTooLong => string.Format(Format.PtBr, Strings.Tools_BuildNameTooLong, e.Message),
                IsoBuildProblem.Link => string.Format(Format.PtBr, Strings.Tools_BuildLink, e.Message),
                IsoBuildProblem.MissingPart => string.Format(Format.PtBr, Strings.Tools_BuildMissingPart, e.Message),
                IsoBuildProblem.SourceChanged => string.Format(Format.PtBr, Strings.Tools_BuildChanged, e.Message),
                _ => string.Format(Format.PtBr, Strings.Tools_BuildFailed, e.Message),
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            BuildText = string.Format(Format.PtBr, Strings.Tools_BuildFailed, e.Message);
        }
        finally
        {
            IsBuilding = false;
            _buildStop = null;
        }
    }

    private bool CanCancelBuild() => IsBuilding;

    [RelayCommand(CanExecute = nameof(CanCancelBuild))]
    private void CancelBuild() => _buildStop?.Cancel();

    /// <summary>A disc image is being made or taken apart on this computer's disk.</summary>
    public bool IsWriting => IsBuilding || IsExtracting;

    /// <summary>The window is closing: what is being written stops.</summary>
    public void StopWriting()
    {
        _buildStop?.Cancel();
        _extractStop?.Cancel();
    }

    private static long? FreeBytes(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    private bool CanCompare() => !IsComparing;

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private async Task CompareAsync()
    {
        if (_session is not { } session) return;
        if (dialogs.PickFiles(Strings.Tools_PickAnyTitle) is not [var path, ..]) return;
        IsComparing = true;
        Progress = 0;
        var name = Path.GetFileName(path);
        CompareText = string.Format(Format.PtBr, Strings.Tools_Comparing, name);
        try
        {
            var r = await Md5Check.CompareAsync(session.Web, path, new Progress<double>(p => Progress = p), CancellationToken.None);
            CompareText = r.Outcome switch
            {
                CompareOutcome.Same => string.Format(Format.PtBr, Strings.Tools_Same, name, r.RemotePath, r.LocalMd5),
                CompareOutcome.DifferentContent => string.Format(Format.PtBr, Strings.Tools_DifferentContent, name, r.RemotePath),
                CompareOutcome.DifferentSize => string.Format(Format.PtBr, Strings.Tools_DifferentSize, name, Format.Size(new FileInfo(path).Length), Format.Size(r.RemoteSize ?? 0)),
                CompareOutcome.SameSizeOnly => string.Format(Format.PtBr, Strings.Tools_SameSizeOnly, name, Format.Size(Md5Check.MaxBytesForConsoleSum)),
                CompareOutcome.NotOnConsole => string.Format(Format.PtBr, Strings.Tools_NotOnConsole, name),
                CompareOutcome.NotSendable => string.Format(Format.PtBr, Strings.Tools_NotSendable, name),
                _ => Strings.Tools_NoAnswer,
            };
        }
        catch (Exception e) when (e is WebManUnreachableException or IOException or UnauthorizedAccessException)
        {
            CompareText = Strings.Tools_NoAnswer;
        }
        finally
        {
            IsComparing = false;
        }
    }
}
