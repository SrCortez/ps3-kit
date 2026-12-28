using System.Globalization;

namespace PS3Kit.App;

/// <summary>
/// The language of the interface: Portuguese (the texts in <c>Strings.resx</c>), English (<c>Strings.en.resx</c>) or Spanish
/// (<c>Strings.es.resx</c>). With no choice saved it follows Windows: its own language when it is one of the three, English on
/// any other. Applied once, before the first window; changing it takes effect the next time the program opens.
/// </summary>
public static class Language
{
    public const string Portuguese = "pt";
    public const string English = "en";
    public const string Spanish = "es";

    public static IReadOnlyList<string> All { get; } = [Portuguese, English, Spanish];

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo EsEs = CultureInfo.GetCultureInfo("es-ES");

    /// <summary>What is in use now.</summary>
    public static string Current => Strings.Culture?.TwoLetterISOLanguageName is { } l && All.Contains(l) ? l : Portuguese;

    /// <summary>Numbers and dates follow the language of the texts ("2,5 GB" or "2.5 GB").</summary>
    public static CultureInfo Culture => CultureOf(Current);

    public static CultureInfo CultureOf(string language) => language switch { English => EnUs, Spanish => EsEs, _ => PtBr };

    public static string Resolve(string? saved, CultureInfo windows) =>
        saved is not null && All.Contains(saved) ? saved
        : All.Contains(windows.TwoLetterISOLanguageName) ? windows.TwoLetterISOLanguageName : English;

    public static void Apply(string? saved)
    {
        var language = Resolve(saved, CultureInfo.CurrentUICulture);
        Strings.Culture = CultureOf(language);
        PS3Kit.Core.Say.Language = language;   // the core keeps its few texts in the three languages
    }

    /// <summary>"--lang=pt", "--lang=en" or "--lang=es" on the command line wins over what is saved (for trying it out).</summary>
    public static string? FromArgs(IReadOnlyList<string> args) =>
        args.Select(a => a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase) ? a[7..].ToLowerInvariant() : null).FirstOrDefault(a => a is not null && All.Contains(a));
}
