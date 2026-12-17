using System.Globalization;

namespace PS3Kit.App;

/// <summary>
/// The language of the interface: Portuguese (the texts in <c>Strings.resx</c>) or English (<c>Strings.en.resx</c>). With no
/// choice saved it follows Windows: Portuguese on a Portuguese Windows, English on any other. Applied once, before the first
/// window; changing it takes effect the next time the program opens.
/// </summary>
public static class Language
{
    public const string Portuguese = "pt";
    public const string English = "en";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly CultureInfo EnUs = CultureInfo.GetCultureInfo("en-US");

    /// <summary>What is in use now.</summary>
    public static string Current => Strings.Culture?.TwoLetterISOLanguageName == English ? English : Portuguese;

    /// <summary>The other one, for the "switch" button.</summary>
    public static string Other => Current == English ? Portuguese : English;

    /// <summary>Numbers and dates follow the language of the texts ("2,5 GB" or "2.5 GB").</summary>
    public static CultureInfo Culture => Current == English ? EnUs : PtBr;

    public static string Resolve(string? saved, CultureInfo windows) =>
        saved is Portuguese or English ? saved : windows.TwoLetterISOLanguageName == Portuguese ? Portuguese : English;

    public static void Apply(string? saved)
    {
        var english = Resolve(saved, CultureInfo.CurrentUICulture) == English;
        Strings.Culture = english ? EnUs : PtBr;
        PS3Kit.Core.Say.English = english;   // the core keeps its few texts in both languages
    }

    /// <summary>"--lang=en" or "--lang=pt" on the command line wins over what is saved (for trying it out).</summary>
    public static string? FromArgs(IReadOnlyList<string> args) =>
        args.Select(a => a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase) ? a[7..].ToLowerInvariant() : null).FirstOrDefault(a => a is Portuguese or English);
}
