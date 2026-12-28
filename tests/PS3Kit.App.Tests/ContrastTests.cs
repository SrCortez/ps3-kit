using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace PS3Kit.App.Tests;

/// <summary>The light colours against WCAG 2.1 AA: 4.5:1 for text, 3:1 for the edge of a field and for the focus and progress marks.</summary>
public class ContrastTests
{
    private static string Themes([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "PS3Kit.App", "Themes");

    private static readonly Dictionary<string, string> Colors =
        Regex.Matches(File.ReadAllText(Path.Combine(Themes(), "Colors.Light.xaml")), "x:Key=\"(\\w+)\" Color=\"#(\\w{6})\"")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var v = Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(0) + 0.7152 * Channel(2) + 0.0722 * Channel(4);
    }

    private static double Ratio(string a, string b)
    {
        double x = Luminance(Colors[a]), y = Luminance(Colors[b]);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    [Theory]
    [InlineData("BrushText", "BrushBackground")]
    [InlineData("BrushTextMuted", "BrushBackground")]
    [InlineData("BrushTextMuted", "BrushTableHeader")]
    [InlineData("BrushTextMuted", "BrushAccentSoft")]
    [InlineData("BrushLink", "BrushBackground")]
    [InlineData("BrushLink", "BrushAccentSoft")]
    [InlineData("BrushLink", "BrushWarningBackground")]
    [InlineData("BrushAccentText", "BrushAccent")]
    [InlineData("BrushAccentText", "BrushError")]
    [InlineData("BrushError", "BrushBackground")]
    [InlineData("BrushError", "BrushErrorBackground")]
    [InlineData("BrushWarning", "BrushWarningBackground")]
    [InlineData("BrushSuccess", "BrushSuccessBackground")]
    [InlineData("BrushInfo", "BrushInfoBackground")]
    [InlineData("BrushNavText", "BrushNavHover")]
    public void Text_HasEnoughContrast(string text, string background) =>
        Assert.True(Ratio(text, background) >= 4.5, $"{text} on {background}: {Ratio(text, background):0.00}");

    [Theory]
    [InlineData("BrushInputBorder", "BrushBackground")]
    [InlineData("BrushInputBorder", "BrushSurface")]
    [InlineData("BrushFocus", "BrushBackground")]
    [InlineData("BrushAccent", "BrushTrack")]
    public void Edges_AndMarks_CanBeSeen(string mark, string background) =>
        Assert.True(Ratio(mark, background) >= 3, $"{mark} on {background}: {Ratio(mark, background):0.00}");

    [Fact]
    public void HighContrast_HasEveryColourOfTheLightTheme()
    {
        static HashSet<string> Keys(string file) =>
            Regex.Matches(File.ReadAllText(Path.Combine(Themes(), file)), "x:Key=\"(\\w+)\"").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Empty(Keys("Colors.Light.xaml").Except(Keys("Colors.HighContrast.xaml")));
    }
}
