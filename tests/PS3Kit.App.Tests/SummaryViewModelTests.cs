using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Tests;

public class SummaryViewModelTests
{
    [Fact]
    public void Short_CountsEachOutcome_ForTheNoticeBesideTheClock()
    {
        var summary = new SummaryViewModel(["A", "B"], [new FailedRow("C", "motivo")], [], ["D"]);
        Assert.Equal("Concluídos: 2 · Sem confirmação: 1 · Com falha: 1 · Pulados: 0", summary.Short);
        Assert.Equal("abc", PS3Kit.App.Services.TrayIcon.Cut("abc", 3));
        Assert.Equal("ab…", PS3Kit.App.Services.TrayIcon.Cut("abcd", 3));
    }

    [Fact]
    public void Footer_SomethingDone_SaysItShowsOnXmb()
    {
        var s = new SummaryViewModel(["Jogo"], [], []);
        Assert.Equal(Strings.Summary_RefreshNote, s.FooterText);
    }

    [Fact]
    public void Unconfirmed_HasItsOwnList_AndIsNotCountedAsInstalled()
    {
        var s = new SummaryViewModel([], [], [], ["Programa"]);
        Assert.True(s.HasUnconfirmed);
        Assert.False(s.HasDone);
        Assert.Equal("Enviados, sem confirmação da instalação (1)", s.UnconfirmedTitle);
        Assert.Equal(Strings.Summary_RefreshNote, s.FooterText);
    }

    [Fact]
    public void Footer_NothingDone_DoesNotPromiseAnything()
    {
        var s = new SummaryViewModel([], [new FailedRow("Jogo", "motivo")], []);
        Assert.Equal(Strings.Summary_NothingDone, s.FooterText);
        Assert.DoesNotContain("XMB", s.FooterText);
    }
}
