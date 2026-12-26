using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.App.Services;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.ViewModels;

/// <summary>The strip under the header that says a newer PS3 Kit was published. It only tells and opens the page; nothing is downloaded.</summary>
public sealed partial class UpdateViewModel(IOwnReleaseCheck? releases, IShellService shell, AppConfig config, string currentVersion) : ObservableObject
{
    private string? _page;

    /// <summary>Null when there is nothing to say: the strip is then not there.</summary>
    [ObservableProperty] public partial string? Text { get; private set; }

    /// <summary>The choice in the "Sobre" window.</summary>
    public bool Enabled
    {
        get => config.CheckOwnVersion;
        set
        {
            config.CheckOwnVersion = value;
            if (!value) Text = null;
            OnPropertyChanged();
        }
    }

    /// <summary>Asks once. With no internet, nothing newer, or the choice off, nothing is shown.</summary>
    public async Task CheckAsync()
    {
        if (releases is null || !Enabled || WebManVersion.Find(currentVersion) is not { } mine) return;
        var latest = await releases.LatestAsync(CancellationToken.None);
        if (latest is null || !Enabled || latest.Version.CompareTo(mine) <= 0) return;
        // The page is always ours; it follows the language of the interface.
        _page = GitHubOwnReleaseCheck.UpdatePageFor(Language.Current);
        Text = string.Format(Format.PtBr, Strings.Update_Text, latest.Version, mine);
    }

    [RelayCommand]
    private void Open()
    {
        if (_page is not null) shell.OpenPage(_page);
    }

    /// <summary>Until the program is opened again.</summary>
    [RelayCommand]
    private void Later() => Text = null;
}
