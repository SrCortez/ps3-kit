using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Tests;

public class FaqTests
{
    [Fact]
    public void Faq_EmbeddedPage_HasHeadingsQuestionsAndAnswers()
    {
        var blocks = new FaqViewModel(FaqViewModel.ReadEmbedded()).Blocks;
        Assert.Contains(blocks, b => b.Kind == FaqBlockKind.Heading);
        Assert.Contains(blocks, b => b.Kind == FaqBlockKind.Question && b.Text.EndsWith('?'));
        Assert.DoesNotContain(blocks, b => b.Text.Contains("**", StringComparison.Ordinal));
        Assert.DoesNotContain(blocks, b => b.Text.Contains('`'));
        Assert.DoesNotContain(blocks, b => b.Text.Contains("fonte única", StringComparison.Ordinal));
        Assert.Equal(FaqBlockKind.Heading, blocks[0].Kind);
    }

    [Fact]
    public void Faq_Parse_SkipsCommentsAndCodeMarksInQuestions()
    {
        var blocks = FaqViewModel.Parse("# T\n\n<!-- nota\nde duas linhas -->\n\n**Abre `setup.ps3`?**\nNão. <!-- x -->\n");
        Assert.Equal([new FaqBlock(FaqBlockKind.Question, "Abre setup.ps3?"), new FaqBlock(FaqBlockKind.Text, "Não. <!-- x -->")], blocks);
    }

    [Fact]
    public void Faq_Parse_SkipsPageTitleAndJoinsLines()
    {
        var blocks = FaqViewModel.Parse("# Título\n\n## Rede\n\n**Pergunta?**\nLinha um\nlinha **dois**.\n");
        Assert.Equal(
            [new FaqBlock(FaqBlockKind.Heading, "Rede"), new FaqBlock(FaqBlockKind.Question, "Pergunta?"), new FaqBlock(FaqBlockKind.Text, "Linha um linha dois.")],
            blocks);
    }
}
