using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>
/// The "Console" screen: what the PS3 says about itself (temperatures, fan, space, what it is doing), the buttons that act on
/// it, and whether the author published a newer webMAN. It only knows how to refresh once; the screen calls it on a timer
/// while it is visible.
/// </summary>
public sealed partial class ConsoleViewModel : ObservableObject
{
    /// <summary>Below this the screen explains how space can be found.</summary>
    public const double LowSpaceGb = 10;

    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly IReleaseCheck? _releases;
    private readonly AppConfig _config;
    private readonly Func<bool> _queueRunning;
    private readonly Func<DateTime> _now;
    private Ps3Session? _session;
    private bool _refreshing;
    private string? _releasePage;

    public ConsoleViewModel(IDialogService dialogs, IShellService shell, AppConfig config, Func<bool> queueRunning,
        IReleaseCheck? releases = null, Func<DateTime>? now = null)
    {
        _dialogs = dialogs;
        _shell = shell;
        _config = config;
        _queueRunning = queueRunning;
        _releases = releases;
        _now = now ?? (() => DateTime.Now);
        CheckWebManVersion = config.CheckWebManVersion;
    }

    public event Action? BackRequested;

    [ObservableProperty] public partial string Title { get; private set; } = "";
    [ObservableProperty] public partial string CpuText { get; private set; } = Strings.Connect_Unknown;
    [ObservableProperty] public partial string RsxText { get; private set; } = Strings.Connect_Unknown;
    [ObservableProperty] public partial string FanText { get; private set; } = Strings.Connect_Unknown;
    [ObservableProperty] public partial string FreeText { get; private set; } = Strings.Connect_Unknown;
    [ObservableProperty] public partial string UptimeText { get; private set; } = Strings.Connect_Unknown;
    [ObservableProperty] public partial string ActivityText { get; private set; } = Strings.Console_Idle;

    /// <summary>"Lido às 21:40:05", or that the PS3 did not answer (the last numbers stay on the screen).</summary>
    [ObservableProperty] public partial string? ReadText { get; private set; }

    [ObservableProperty] public partial string? LowSpaceHint { get; private set; }

    /// <summary>The result of the last button, or why it did nothing.</summary>
    [ObservableProperty] public partial string? Notice { get; private set; }

    /// <summary>"Há uma versão mais nova do webMAN MOD…"; null when there is nothing to say.</summary>
    [ObservableProperty] public partial string? NewVersionText { get; private set; }

    [ObservableProperty] public partial bool CheckWebManVersion { get; set; }

    partial void OnCheckWebManVersionChanged(bool value)
    {
        _config.CheckWebManVersion = value;
        if (!value) NewVersionText = null;
    }

    /// <summary>Why the buttons are off; empty when they can be used.</summary>
    public string ActionDisabledReason => _queueRunning() ? Strings.Console_QueueRunning : SaveCopying() ? Strings.Console_SaveCopying : "";

    /// <summary>Whether a save is being copied to or from the PS3 (the "Saves" screen).</summary>
    internal Func<bool> SaveCopying { get; set; } = () => false;

    public void Attach(Ps3Session session)
    {
        _session = session;
        Title = string.Format(Format.PtBr, Strings.Console_Title, session.Ip);
        CpuText = RsxText = FanText = UptimeText = Strings.Connect_Unknown;
        FreeText = session.Info.FreeGb is { } gb ? Gb(gb) : Strings.Connect_Unknown;
        ActivityText = Strings.Console_Idle;
        ReadText = Notice = NewVersionText = LowSpaceHint = null;
        _releasePage = null;
    }

    /// <summary>The queue started or stopped: the buttons follow.</summary>
    public void QueueStateChanged()
    {
        OnPropertyChanged(nameof(ActionDisabledReason));
        RestartCommand.NotifyCanExecuteChanged();
        ShutdownCommand.NotifyCanExecuteChanged();
        ReloadXmbCommand.NotifyCanExecuteChanged();
        RefreshListCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reads the PS3 once. A reading still on its way does not start another.</summary>
    public async Task RefreshAsync()
    {
        if (_session is not { } session || _refreshing) return;
        _refreshing = true;
        try
        {
            var status = await session.Web.StatusAsync(CancellationToken.None);
            if (!ReferenceEquals(session, _session)) return;   // another PS3 was chosen meanwhile
            if (status is null)
            {
                ReadText = Strings.Console_NoAnswer;
                return;
            }
            CpuText = status.CpuC is { } cpu
                ? status.CpuMaxC is { } max ? string.Format(Format.PtBr, Strings.Console_TempWithMax, cpu, max) : string.Format(Format.PtBr, Strings.Console_Temp, cpu)
                : Strings.Connect_Unknown;
            RsxText = status.RsxC is { } rsx ? string.Format(Format.PtBr, Strings.Console_Temp, rsx) : Strings.Connect_Unknown;
            FanText = status.FanPercent is { } fan ? string.Format(Format.PtBr, Strings.Console_Percent, fan) : Strings.Connect_Unknown;
            FreeText = status.FreeGb is { } gb ? Gb(gb) : Strings.Connect_Unknown;
            UptimeText = status.Uptime is { } up ? string.Format(Format.PtBr, Strings.Console_Uptime, (int)up.TotalHours, up.Minutes) : Strings.Connect_Unknown;
            ActivityText = status.IsInstalling ? Strings.Console_Installing : status.Activity ?? Strings.Console_Idle;
            LowSpaceHint = status.FreeGb is < LowSpaceGb ? Strings.Console_LowSpaceHint : null;
            ReadText = string.Format(Format.PtBr, Strings.Console_ReadAt, _now());
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>Asks the author's page for the newest webMAN, when allowed. No internet = nothing shown.</summary>
    public async Task CheckVersionAsync()
    {
        if (_session is not { } session || _releases is null || !CheckWebManVersion) return;
        var mine = WebManVersion.Find(session.Info.Version);
        if (mine is null) return;
        var latest = await _releases.LatestWebManAsync(CancellationToken.None);
        if (!ReferenceEquals(session, _session) || !CheckWebManVersion) return;
        if (latest is not null && latest.Version.CompareTo(mine) > 0)
        {
            _releasePage = latest.PageUrl;
            NewVersionText = string.Format(Format.PtBr, Strings.Console_NewVersion, latest.Version, mine);
        }
        else
        {
            NewVersionText = null;
        }
        OpenReleasePageCommand.NotifyCanExecuteChanged();
    }

    private bool CanOpenReleasePage() => _releasePage is not null;

    [RelayCommand(CanExecute = nameof(CanOpenReleasePage))]
    private void OpenReleasePage() => _shell.OpenPage(_releasePage!);

    [RelayCommand]
    private void Back() => BackRequested?.Invoke();

    private bool CanAct() => _session is not null && !_queueRunning() && !SaveCopying();

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task RestartAsync() => ActAsync(Strings.Console_RestartQuestion, "/restart.ps3", Strings.Console_RestartDone);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task ShutdownAsync() => ActAsync(Strings.Console_ShutdownQuestion, "/shutdown.ps3", Strings.Console_ShutdownDone);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task ReloadXmbAsync() => ActAsync(Strings.Console_ReloadXmbQuestion, "/reloadxmb.ps3", Strings.Console_ReloadXmbDone);

    [RelayCommand(CanExecute = nameof(CanAct))]
    private Task RefreshListAsync() => ActAsync(Strings.Console_RefreshListQuestion, null, Strings.Console_RefreshListDone);

    /// <param name="command">The webMAN command; null = the "refresh the list of games" call the queue also uses.</param>
    private async Task ActAsync(string question, string? command, string done)
    {
        // Checked again here: the queue may have started between the screen enabling the button and the click.
        if (_session is not { } session || _queueRunning()) { Notice = Strings.Console_QueueRunning; return; }
        if (SaveCopying()) { Notice = Strings.Console_SaveCopying; return; }
        if (!_dialogs.Confirm(question)) return;
        try
        {
            if (command is null) await session.Web.RefreshAsync(CancellationToken.None);
            else await session.Web.GetAsync(command, CancellationToken.None);
            Notice = done;
        }
        catch (Exception e) when (e is WebManUnreachableException or HttpRequestException or IOException)
        {
            Notice = Strings.Console_ActionFailed;
        }
    }

    private static string Gb(double gb) => string.Format(Format.PtBr, Strings.Console_FreeGb, gb);
}
