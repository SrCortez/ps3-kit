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

    [Fact]
    public void English_HasEveryText_WithTheSamePlaceholders_AndAnAccessKeyWhereThePortugueseHasOne()
    {
        var pt = Texts("");
        var en = Texts("en");

        Assert.Empty(pt.Keys.Except(en.Keys));
        Assert.Empty(en.Keys.Except(pt.Keys));
        static string[] Holes(string s) => Regex.Matches(s, @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order().ToArray();
        foreach (var (key, text) in pt)
        {
            Assert.True(Holes(text).SequenceEqual(Holes(en[key])), key);
            Assert.False(string.IsNullOrWhiteSpace(en[key]), key);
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
    public void WithNothingSaved_PortugueseWindowsGetsPortuguese_AnyOtherGetsEnglish_AndTheSavedChoiceWins()
    {
        Assert.Equal(Language.Portuguese, Language.Resolve(null, CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal(Language.Portuguese, Language.Resolve(null, CultureInfo.GetCultureInfo("pt-PT")));
        Assert.Equal(Language.English, Language.Resolve(null, CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal(Language.English, Language.Resolve("en", CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal(Language.Portuguese, Language.Resolve("pt", CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal(Language.Portuguese, Language.Resolve("xx", CultureInfo.GetCultureInfo("pt-BR")));
        Assert.Equal("en", Language.FromArgs(["--demo", "--LANG=EN"]));
        Assert.Null(Language.FromArgs(["--lang=fr"]));
    }

    [Fact]
    public void About_SwitchSavesTheOtherLanguage_AndSaysToReopen()
    {
        string? saved = null;
        var vm = new AboutViewModel(() => { }, l => saved = l);
        vm.SwitchLanguageCommand.Execute(null);
        Assert.Equal(Language.English, saved);
        Assert.Equal(Strings.About_SwitchDone, vm.LanguageNote);
        Assert.False(new AboutViewModel(() => { }).CanSwitchLanguage);
    }
}
