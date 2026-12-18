using System.Collections.ObjectModel;
using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Errors;
using PS3Kit.App.Services;
using PS3Kit.Core.Connect;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>A PS3 in the "Procurar PS3" list.</summary>
public sealed record FoundRow(string Ip, WebManInfo Info)
{
    public string Text => string.Format(Format.PtBr, Strings.Connect_FoundLine, Ip, Describe(Info));

    /// <summary>What a screen reader says for the line: WPF takes the name of a list item from here.</summary>
    public override string ToString() => Text;

    internal static string Describe(WebManInfo info) => string.Format(Format.PtBr, Strings.Connect_InfoLine,
        info.Firmware ?? Strings.Connect_Unknown, info.Version ?? Strings.Connect_Unknown,
        info.FreeGb is { } gb ? gb.ToString("0.0", Format.PtBr) : Strings.Connect_Unknown);
}

/// <summary>A line of the network card list; a null id is "automatic".</summary>
public sealed record CardChoice(string? Id, string Text)
{
    public override string ToString() => Text;
}

/// <summary>A console connected to before: its nickname (editable in place), and "Conectar" with the address it had last time.</summary>
public sealed partial class SavedConsoleRow : ObservableObject
{
    private readonly AppConfig _config;
    private readonly Action<SavedConsoleRow> _connect;
    private readonly Action<SavedConsoleRow> _forget;

    public SavedConsoleRow(SavedConsole console, AppConfig config, Action<SavedConsoleRow> connect, Action<SavedConsoleRow> forget)
    {
        Id = console.Id;
        Ip = console.Ip;
        _config = config;
        _connect = connect;
        _forget = forget;
        Name = console.Name;
    }

    public string Id { get; }
    public string Ip { get; }

    public override string ToString() => Name + " — " + Ip;

    [ObservableProperty] public partial string Name { get; set; }

    partial void OnNameChanged(string value)
    {
        if (_config is not null) _config.RenameConsole(Id, value);
    }

    [RelayCommand]
    private void Connect() => _connect(this);

    [RelayCommand]
    private void Forget() => _forget(this);
}

/// <summary>The "Conectar" screen: find the PS3 on the network or type its address, with the diagnosis hints when it does not answer.</summary>
public sealed partial class ConnectViewModel : ObservableObject
{
    private readonly IPs3Network _net;
    private readonly AppConfig _config;
    private readonly IDialogService _dialogs;

    public ConnectViewModel(IPs3Network net, AppConfig config, IDialogService dialogs)
    {
        _net = net;
        _config = config;
        _dialogs = dialogs;
        Ip = config.LoadLastIp() ?? "";
        FtpUser = config.LoadFtpUser() ?? "";
        HasSavedFtpLogin = FtpUser.Length > 0;
        LoadSaved();
        RefreshCards();
    }

    /// <summary>"Automático" and the cards that are on now.</summary>
    public ObservableCollection<CardChoice> Cards { get; } = [];

    /// <summary>With one card there is nothing to choose, unless another was chosen before.</summary>
    [ObservableProperty] public partial bool HasCardChoice { get; private set; }

    [ObservableProperty] public partial CardChoice? SelectedCard { get; set; }

    /// <summary>The card chosen before is off: the program goes on in automatic and says so.</summary>
    [ObservableProperty] public partial string? CardNote { get; private set; }

    /// <summary>The PS3 seems to be plugged straight into this computer: what to type on it. Null when it does not.</summary>
    [ObservableProperty] public partial string? DirectCableText { get; private set; }

    private bool _fillingCards;

    /// <summary>Reads the cards again: at the start, before a search and when Windows says the network changed.</summary>
    public void RefreshCards()
    {
        IReadOnlyList<NetworkCard> cards;
        try { cards = _net.Cards(); }
        catch (System.Net.NetworkInformation.NetworkInformationException) { return; }   // the list stays as it was
        var wanted = _config.NetworkCard;
        var choices = new List<CardChoice> { new(null, Strings.Connect_CardAuto) };
        choices.AddRange(cards.Select(c => new CardChoice(c.Id,
            string.Format(Format.PtBr, c.IsVirtual ? Strings.Connect_CardVirtualLine : Strings.Connect_CardLine, c.Name, c.Address))));
        _fillingCards = true;
        try
        {
            if (!choices.SequenceEqual(Cards))
            {
                SelectedCard = null;
                Cards.Clear();
                foreach (var c in choices) Cards.Add(c);
            }
            SelectedCard = Cards.FirstOrDefault(c => c.Id == wanted) ?? Cards[0];
        }
        finally { _fillingCards = false; }
        HasCardChoice = cards.Count > 1 || wanted is not null;
        CardNote = wanted is not null && SelectedCard.Id is null ? Strings.Connect_CardMissing : null;
        DirectCableText = DirectCable.Detect(cards) is { } d
            ? string.Format(Format.PtBr, Strings.Connect_DirectSteps, d.CardName, d.Ps3Address, d.Mask, d.PcAddress) : null;
    }

    partial void OnSelectedCardChanged(CardChoice? value)
    {
        if (_fillingCards || value is null) return;
        _config.NetworkCard = value.Id;
        CardNote = null;
        HasCardChoice = true;   // the list does not vanish under the person's hand
    }

    /// <summary>The consoles connected to before, with the nickname the person gave each.</summary>
    public ObservableCollection<SavedConsoleRow> Saved { get; } = [];

    public bool HasSaved => Saved.Count > 0;

    private void LoadSaved()
    {
        Saved.Clear();
        foreach (var c in _config.LoadConsoles())
            Saved.Add(new SavedConsoleRow(c, _config, row => { Ip = row.Ip; if (ConnectCommand.CanExecute(null)) ConnectCommand.Execute(null); },
                row => { _config.ForgetConsole(row.Id); LoadSaved(); }));
        OnPropertyChanged(nameof(HasSaved));
    }

    /// <summary>FTP user, for the few consoles where a password was set in webMAN; empty = no login.</summary>
    [ObservableProperty] public partial string FtpUser { get; set; }

    /// <summary>Typed in this session; never shown back. Empty with a saved login = keep the saved password.</summary>
    public string FtpPassword { private get; set; } = "";

    [ObservableProperty] public partial bool HasSavedFtpLogin { get; private set; }

    private void SaveFtpLogin()
    {
        var user = FtpUser.Trim();
        if (user.Length == 0) _config.SaveFtpLogin(null);
        else if (FtpPassword.Length > 0 || !HasSavedFtpLogin || user != _config.LoadFtpUser())
            _config.SaveFtpLogin(new FtpLogin(user, FtpPassword));
        HasSavedFtpLogin = user.Length > 0;
    }

    /// <summary>webMAN answered: the main screen moves on to the queue.</summary>
    public event Action<Ps3Session>? Connected;

    public ObservableCollection<FoundRow> Found { get; } = [];

    /// <summary>The diagnosis, one sentence per hint, in Portuguese.</summary>
    public ObservableCollection<string> Hints { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    [NotifyPropertyChangedFor(nameof(ConnectDisabledReason))]
    public partial string Ip { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(ScanCommand))]
    [NotifyPropertyChangedFor(nameof(ConnectDisabledReason), nameof(ScanDisabledReason), nameof(FoundEmptyText), nameof(CanChooseCard))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty] public partial string? Status { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FoundEmptyText))]
    public partial bool Scanned { get; private set; }

    [ObservableProperty] public partial FoundRow? SelectedFound { get; set; }

    partial void OnSelectedFoundChanged(FoundRow? value)
    {
        if (value is not null) Ip = value.Ip;
    }

    public bool HasHints => Hints.Count > 0;

    /// <summary>What the empty list says: before a search, during it and after a search that found nothing.</summary>
    public string FoundEmptyText => IsBusy && !Scanned ? Strings.Connect_Searching
        : Scanned ? Strings.Connect_NoneFound : Strings.Connect_EmptyBeforeScan;

    public bool CanChooseCard => !IsBusy;

    public string ScanDisabledReason => IsBusy ? Strings.Reason_Busy : "";

    public string ConnectDisabledReason => IsBusy ? Strings.Reason_Busy : IsValidIp(Ip) ? "" : Strings.Reason_TypeIp;

    internal static bool IsValidIp(string? ip) =>
        ip is not null && IPAddress.TryParse(ip.Trim(), out var a) && a.AddressFamily == AddressFamily.InterNetwork
        && ip.Trim().Count(c => c == '.') == 3;

    private bool CanScan() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanScan))]
    private async Task ScanAsync()
    {
        RefreshCards();
        IsBusy = true;
        Scanned = false;
        Found.Clear();
        SetHints([]);
        Status = Strings.Connect_Searching;
        try
        {
            var found = await _net.ScanAsync(CancellationToken.None);
            foreach (var f in found) Found.Add(new FoundRow(f.Ip, f.Info));
            if (found.Count >= 1) Ip = found[0].Ip;
            Status = found.Count switch
            {
                0 => Strings.Connect_NoneFound,
                1 => Strings.Connect_FoundOne,
                _ => string.Format(Format.PtBr, Strings.Connect_FoundMany, found.Count),
            };
            if (found.Count == 0)
                SetHints(ConnectionDiagnoser.Diagnose(new DiagnosisInput(null, [], false, false, false, null)));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Status = ErrorReporter.Banner(e, Strings.Connect_ScanFailed);
        }
        finally
        {
            Scanned = true;
            IsBusy = false;
        }
    }

    private bool CanConnect() => !IsBusy && IsValidIp(Ip);

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        var ip = Ip.Trim();
        IsBusy = true;
        SetHints([]);
        Status = string.Format(Format.PtBr, Strings.Connect_Connecting, ip);
        try
        {
            var result = await _net.ConnectAsync(ip, CancellationToken.None);
            SetHints(result.Hints);
            if (result.Web is null || result.Info is null)
            {
                Status = string.Format(Format.PtBr, Strings.Connect_NoAnswer, ip);
                return;
            }
            _config.SaveLastIp(ip);
            SaveFtpLogin();
            if (result.Info.ConsoleId is { } id)
            {
                _config.RememberConsole(id, ip);
                LoadSaved();
            }
            Status = string.Format(Format.PtBr, Strings.Connect_Connected, ip);
            Connected?.Invoke(new Ps3Session(ip, result.Web, result.Info, result.Hints));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Status = ErrorReporter.BannerOrWindow(_dialogs, e, Strings.Connect_Failed);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void SetHints(IEnumerable<Hint> hints)
    {
        Hints.Clear();
        foreach (var h in hints) Hints.Add(HintTexts.For(h));
        OnPropertyChanged(nameof(HasHints));
    }
}
