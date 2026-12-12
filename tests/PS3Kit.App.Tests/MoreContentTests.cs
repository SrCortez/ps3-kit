using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;

namespace PS3Kit.App.Tests;

/// <summary>Disc images of other consoles in the queue: the question when the type is not certain, the warnings, and "Iniciar agora".</summary>
[Collection(SharedRecords.Name)]
public sealed class MoreContentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-more-" + Guid.NewGuid().ToString("N"));
    private readonly SynchronizationContext? _saved = SynchronizationContext.Current;
    private readonly FakeNetwork _net = new();
    private readonly FakeDialogs _dialogs = new();

    public MoreContentTests()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        Directory.CreateDirectory(_dir);
        PS3Kit.App.Errors.SendLog.UseFolderForTests(_dir);
        PS3Kit.App.Errors.ErrorLog.UseFolderForTests(_dir);
        _net.Web.Finishes = true;
    }

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(_saved);
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private QueueViewModel Make()
    {
        var queue = new QueueViewModel(_net, new SentRegistry(Path.Combine(_dir, "enviados.json")), _dialogs, new NoTaskbar(), new AwakeCounter().Start);
        queue.Attach(_net.Session);
        return queue;
    }

    private string File_(string name, byte[]? bytes = null)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes ?? new byte[50_000]);
        return p;
    }

    /// <summary>The smallest image the program takes for a PS3 disc: the text of sector 1.</summary>
    private static byte[] Ps3Image()
    {
        var img = new byte[40_000];
        System.Text.Encoding.ASCII.GetBytes("PlayStation3").CopyTo(img, 0x800);
        return img;
    }

    [Fact]
    public async Task AddFolder_GameInFolderForm_IsOneRow_AndIsSentAsOneItem()
    {
        var game = Path.Combine(_dir, "Jogo em Pasta");
        Directory.CreateDirectory(Path.Combine(game, "PS3_GAME"));
        File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "PARAM.SFO"), new byte[10]);
        File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "ICON0.PNG"), new byte[20]);
        _dialogs.PickedFolder = game;
        var queue = Make();

        queue.AddFolderCommand.Execute(null);

        var row = Assert.Single(queue.Games);
        Assert.Equal("Jogo em Pasta", row.Title);
        Assert.Contains(Strings.Kind_GameFolder, row.KindText);

        await queue.StartCommand.ExecuteAsync(null);
        Assert.Equal(["Jogo em Pasta"], _net.Sender.Sent);
    }

    [Fact]
    public void UnknownDisc_ThePersonIsAsked_AndTheAnswerDecidesTheFolder()
    {
        _dialogs.Choice = 4;   // "Filme em DVD"
        var queue = Make();

        queue.AddFiles([File_("ferias.iso")]);

        var (message, options) = Assert.Single(_dialogs.Choices);
        Assert.Contains("ferias.iso", message);
        Assert.Equal(6, options.Count);
        var part = Assert.Single(Assert.Single(queue.Games).Parts);
        Assert.Equal((ItemKind.DvdIso, ItemClassifier.DvdDir), (part.Item.Kind, part.Item.RemoteDir));
        Assert.Equal(Strings.Kind_Dvd, queue.Games[0].KindText);
    }

    [Fact]
    public void UnknownDisc_NoAnswer_StaysOut_WithTheReason()
    {
        _dialogs.Choice = null;
        var queue = Make();

        queue.AddFiles([File_("ferias.iso")]);

        Assert.True(queue.IsEmpty);
        Assert.Contains("ferias.iso", Assert.Single(queue.Rejected));
    }

    [Fact]
    public void KnownDisc_IsNotAsked()
    {
        var queue = Make();
        queue.AddFiles([File_("Jogo.iso", Ps3Image())]);

        Assert.Empty(_dialogs.Choices);
        Assert.Equal(Strings.Kind_Iso, Assert.Single(queue.Games).KindText);
    }

    [Fact]
    public async Task SentDisc_CanBeStartedFromTheSummary_AfterAYes()
    {
        var queue = Make();
        queue.AddFiles([File_("Jogo Bom.iso", Ps3Image()), File_("Jogo Bom.jpg")]);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;
        queue.NotifyOnTv = false;
        await queue.StartCommand.ExecuteAsync(null);

        var play = Assert.Single(summary!.Playable);
        Assert.Contains("Jogo Bom", play.Text);

        _dialogs.Answer = false;
        await play.PlayCommand.ExecuteAsync(null);
        Assert.Empty(_net.Web.Gets);

        _dialogs.Answer = true;
        await play.PlayCommand.ExecuteAsync(null);
        Assert.Equal(["/play.ps3/dev_hdd0/PS3ISO/Jogo%20Bom.iso"], _net.Web.Gets);
        Assert.Equal(Strings.Summary_PlayDone, play.Result);
    }

    [Fact]
    public async Task PackagesAndThemes_HaveNoStartButton()
    {
        var queue = Make();
        queue.AddItems([new QueueItem(@"C:\fila\Jogo.pkg", ItemKind.Package, "K", "Jogo", 1, 1 << 20, ItemClassifier.PackageDir)]);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;
        await queue.StartCommand.ExecuteAsync(null);

        Assert.False(summary!.HasPlayable);
    }
}
