using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PS3Kit.Core.About;

namespace PS3Kit.App.ViewModels;

/// <summary>One of the languages the program can change to; the button is written in that language.</summary>
public sealed record LanguageChoice(string Code, string Label);

/// <summary>The "Sobre" window: version, the free-software sentence, the credits and the license text.</summary>
public sealed partial class AboutViewModel(Action showLicenses, Action<string>? saveLanguage = null, UpdateViewModel? update = null) : ObservableObject
{
    /// <summary>Holds the "tell me of new versions" choice; null where there is none.</summary>
    public UpdateViewModel? Update => update;

    public string VersionText => string.Format(Format.PtBr, Strings.About_Version, AppInfo.Version);

    public IReadOnlyList<CreditLine> BundledCredits { get; } = Credits.Bundled();

    [RelayCommand]
    private void ShowLicenses() => showLicenses();

    /// <summary>The languages not in use now; empty where the choice cannot be saved.</summary>
    public IReadOnlyList<LanguageChoice> OtherLanguages { get; } = saveLanguage is null ? []
        : [.. Language.All.Where(l => l != Language.Current).Select(l => new LanguageChoice(l, In(l, nameof(Strings.About_SwitchLanguage))))];

    private static string In(string language, string key) => Strings.ResourceManager.GetString(key, Language.CultureOf(language)) ?? key;

    /// <summary>Said in the language the person is switching to: it is the one they can read.</summary>
    [ObservableProperty] public partial string? LanguageNote { get; private set; }

    /// <summary>Saves the chosen language; it shows the next time the program opens.</summary>
    [RelayCommand]
    private void SwitchLanguage(string language)
    {
        saveLanguage?.Invoke(language);
        LanguageNote = In(language, nameof(Strings.About_SwitchDone));
    }
}
