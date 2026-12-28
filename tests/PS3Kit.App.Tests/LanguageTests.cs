using System.Collections;
using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Tests;

internal static class TestLanguage
{
    /// <summary>The tests read the Portuguese texts whatever the language of the machine that runs them.</summary>
    [ModuleInitializer]
    internal static void Portuguese() => Language.Apply(Language.Portuguese);
}

public sealed class LanguageTests
{
    private static Dictionary<string, string> Texts(string culture)
    {
        var set = Strings.ResourceManager.GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException("no texts for " + culture);
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public void EachTranslation_HasEveryText_WithTheSamePlaceholders_AndAnAccessKeyWhereThePortugueseHasOne(string language)
    {
        var pt = Texts("");
        var en = Texts(language);

        Assert.Empty(pt.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(pt.Keys));
        static string[] Holes(string s) => Regex.Matches(s, @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order().ToArray();
        foreach (var (key, text) in pt)
        {
            Assert.True(Holes(text).SequenceEqual(Holes(en[key])), key);
            Assert.False(string.IsNullOrWhiteSpace(en[key]), key);
            Assert.Equal(Regex.IsMatch(text, @"(?<!PS3)_\w"), Regex.IsMatch(en[key], @"(?<!PS3)_\w"));
        }
        // Where both languages may say the same thing; everything else must have been translated.
        var same = pt.Where(p => p.Value == en[p.Key] && p.Value.Any(char.IsLetter)).Select(p => p.Key).ToList();
        Assert.All(same, k => Assert.True(pt[k].Length <= 40 || pt[k].StartsWith('{'), k));
    }

    [Fact]
    public void ConnectionHints_FollowTheLanguageOfTheProgram_NotTheOneOfWindows()
    {
        // The culture goes as an argument: switching the language of the whole program here would disturb the tests running beside this one.
        Assert.StartsWith("The PS3 does not answer", HintTexts.For(PS3Kit.Core.Connect.Hint.GuestOrIsolation, CultureInfo.GetCultureInfo("en-US")));
        Assert.StartsWith("O PS3 não responde", HintTexts.For(PS3Kit.Core.Connect.Hint.GuestOrIsolation, CultureInfo.GetCultureInfo("pt-BR")));
    }

    [Fact]
    public void WithNothingSaved_PortugueseAndSpanishWindowsGetTheirOwn_AnyOtherGetsEnglish_AndTheSavedChoiceWins()
    {
        Assert.Equal(Language.Portuguese, Language.Resolve(null, CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal(Language.Portuguese, Language.Resolve(null, CultureInfo.GetCultureInfo("pt-PT")));
        Assert.Equal(Language.English, Language.Resolve(null, CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal(Language.English, Language.Resolve("en", CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal(Language.Portuguese, Language.Resolve("pt", CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal(Language.Portuguese, Language.Resolve("xx", CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal(Language.Spanish, Language.Resolve(null, CultureInfo.GetCultureInfo("es-MX")));
        Assert.Equal(Language.Spanish, Language.Resolve("es", CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal("es", Language.FromArgs(["--lang=es"]));
        Assert.Equal("en", Language.FromArgs(["--demo", "--LANG=EN"]));
        Assert.Null(Language.FromArgs(["--lang=fr"]));
    }

    [Fact]
    public void About_OffersTheOtherLanguages_SavesTheChosenOne_AndSaysToReopenInIt()
    {
        string? saved = null;
        var vm = new AboutViewModel(() => { }, l => saved = l);
        Assert.Equal([new LanguageChoice("en", "Switch to _English"), new LanguageChoice("es", "Cambiar a e_spañol")], vm.OtherLanguages);
        vm.SwitchLanguageCommand.Execute(Language.Spanish);
        Assert.Equal(Language.Spanish, saved);
        Assert.StartsWith("Listo.", vm.LanguageNote);
        Assert.Empty(new AboutViewModel(() => { }).OtherLanguages);
    }

    [Fact]
    public void Spanish_HasNoPortugueseLeftOver()
    {
        // Letters and words Spanish does not have: a text pasted from the Portuguese would carry one of them.
        var leftover = new Regex(@"[ãõçâêô]|\b(você|não|arquivo|pasta|jogo|console|computador|fila|uma|com)\b", RegexOptions.IgnoreCase);
        Assert.All(Texts("es"), t => Assert.False(leftover.IsMatch(t.Value), t.Key + ": " + t.Value));
        Assert.All(new FaqViewModel(FaqViewModel.ReadEmbedded(Language.Spanish)).Blocks, b => Assert.False(leftover.IsMatch(b.Text), b.Text));
    }
}
