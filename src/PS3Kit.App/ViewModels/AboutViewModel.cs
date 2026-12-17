using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.Core.About;

namespace PS3Kit.App.ViewModels;

/// <summary>The "Sobre" window: version, the free-software sentence, the credits and the license text.</summary>
public sealed partial class AboutViewModel(Action showLicenses, Action<string>? saveLanguage = null, UpdateViewModel? update = null) : ObservableObject
{
    /// <summary>Holds the "tell me of new versions" choice; null where there is none.</summary>
    public UpdateViewModel? Update => update;

    public string VersionText => string.Format(Format.PtBr, Strings.About_Version, AppInfo.Version);

    public IReadOnlyList<CreditLine> BundledCredits { get; } = Credits.Bundled();

    [RelayCommand]
    private void ShowLicenses() => showLicenses();

    public bool CanSwitchLanguage => saveLanguage is not null;

    /// <summary>Said in the language the person is switching to: it is the one they can read.</summary>
    [ObservableProperty] public partial string? LanguageNote { get; private set; }

    /// <summary>Saves the other language; it shows the next time the program opens.</summary>
    [RelayCommand]
    private void SwitchLanguage()
    {
        saveLanguage?.Invoke(Language.Other);
        LanguageNote = Strings.About_SwitchDone;
    }
}
