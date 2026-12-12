using PS3Kit.App;
using PS3Kit.Core.Connect;

namespace PS3Kit.App.Tests;

public class StringsTests
{
    [Fact]
    public void Strings_EveryHintHasText()
    {
        foreach (var hint in Enum.GetValues<Hint>())
        {
            var text = HintTexts.Resources.GetString("Hint_" + hint);
            Assert.False(string.IsNullOrWhiteSpace(text), $"Falta Hint_{hint} em Strings.resx");
            Assert.Equal(text, HintTexts.For(hint));
        }
    }
}

public class FailureTextsTests
{
    [Fact]
    public void Strings_EveryFailureKindHasText()
    {
        foreach (var kind in Enum.GetValues<PS3Kit.Core.Queue.FailureKind>())
        {
            var text = FailureTexts.Resources.GetString("PartFailure_" + kind);
            Assert.False(string.IsNullOrWhiteSpace(text), $"Falta PartFailure_{kind} em Strings.resx");
        }
    }

    [Fact]
    public void FailureText_NeverShowsExceptionMessage_AndSpaceHasNumbers()
    {
        var f = new PS3Kit.Core.Queue.PartFailure(PS3Kit.Core.Queue.FailureKind.Unreachable, new IOException("Falha FTP: Timed out trying to connect"));
        Assert.DoesNotContain("Timed out", FailureTexts.For(f));
        var space = FailureTexts.For(new PS3Kit.Core.Queue.PartFailure(PS3Kit.Core.Queue.FailureKind.Space, FreeGb: 3.25, NeededGb: 10));
        Assert.Contains("3,3 GB livres", space);
        Assert.Contains("10,0 GB", space);
    }
}
