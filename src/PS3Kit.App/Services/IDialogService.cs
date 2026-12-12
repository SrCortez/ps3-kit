using PS3Kit.App.Errors;

namespace PS3Kit.App.Services;

/// <summary>Windows and file pickers, kept out of the ViewModels so they can be tested.</summary>
public interface IDialogService
{
    /// <summary>Yes/No question; true when the user answers Yes.</summary>
    bool Confirm(string message);

    /// <summary>One choice among a few; the index chosen, or null when the person closes the window without choosing.</summary>
    int? Choose(string message, IReadOnlyList<string> options) => null;

    /// <summary>The one error window: the four parts, "Detalhes" closed, copy and the record folder.</summary>
    /// <summary>Asks for a short text (a new name), starting from <paramref name="initial"/>; null = the person gave up.</summary>
    string? AskText(string message, string initial, int maxLength) => null;

    void ShowError(ErrorInfo info);

    /// <summary>The "open file" window for several files; empty when cancelled.</summary>
    IReadOnlyList<string> PickFiles(string? title = null);

    /// <summary>The "Dúvidas frequentes" page; returns when it is closed.</summary>
    /// <summary>One zip of a saved save, starting in <paramref name="folder"/>; null when the person gives up.</summary>
    string? PickSaveZip(string folder) => null;

    string? PickFolder(string? title = null) => null;

    void ShowFaq();

    /// <summary>The "Sobre" window (version, license, credits); returns when it is closed.</summary>
    void ShowAbout();
}
