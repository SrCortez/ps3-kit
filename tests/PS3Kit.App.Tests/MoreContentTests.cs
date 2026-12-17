using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;
using PS3Kit.Core.WebMan;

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

        await queue.AddFolderCommand.ExecuteAsync(null);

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

    /// <summary>The webMAN accepts the request even when nothing opens (seen on the console, 13/12/2026).</summary>
    [Fact]
    public void PlayDone_DoesNotClaimTheGameIsOpening()
    {
        Assert.DoesNotContain("está abrindo", Strings.Summary_PlayDone);
        Assert.Contains("TV", Strings.Summary_PlayDone);
    }

    /// <summary>The smallest image the program takes for a PS2 disc: volume descriptor, root folder and SYSTEM.CNF with BOOT2.</summary>
    private static byte[] Ps2Image()
    {
        var img = new byte[20 * 2048];
        var pvd = 16 * 2048;
        img[pvd] = 1;
        System.Text.Encoding.ASCII.GetBytes("CD001").CopyTo(img, pvd + 1);
        System.Text.Encoding.ASCII.GetBytes("PLAYSTATION".PadRight(32)).CopyTo(img, pvd + 8);
        BitConverter.GetBytes(18).CopyTo(img, pvd + 156 + 2);
        BitConverter.GetBytes(2048).CopyTo(img, pvd + 156 + 10);
        var name = System.Text.Encoding.ASCII.GetBytes("SYSTEM.CNF;1");
        var entry = 18 * 2048;
        img[entry] = (byte)(34 + name.Length);
        BitConverter.GetBytes(19).CopyTo(img, entry + 2);
        BitConverter.GetBytes(20).CopyTo(img, entry + 10);
        img[entry + 32] = (byte)name.Length;
        name.CopyTo(img, entry + 33);
        System.Text.Encoding.ASCII.GetBytes("BOOT2 = cdrom0:\\X;1").CopyTo(img, 19 * 2048);
        return img;
    }

    private async Task<SummaryViewModel> Send(bool hen, params string[] files)
    {
        var queue = new QueueViewModel(_net, new SentRegistry(Path.Combine(_dir, "enviados.json")), _dialogs, new NoTaskbar(), new AwakeCounter().Start);
        queue.Attach(_net.Session with { Info = new WebManInfo("1.47", "4.93 CEX", 200, Hen: hen) });
        queue.AddFiles(files);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;
        queue.NotifyOnTv = false;
        await queue.StartCommand.ExecuteAsync(null);
        return summary!;
    }

    [Fact]
    public async Task PlainPs2Image_OnHen_HasNoStartButton_BecauseItDoesNotOpenThere() =>
        Assert.False((await Send(hen: true, File_("Dois.iso", Ps2Image()))).HasPlayable);

    [Fact]
    public async Task PlainPs2Image_WithoutHen_KeepsTheStartButton() =>
        Assert.Single((await Send(hen: false, File_("Dois.iso", Ps2Image()))).Playable);

    [Fact]
    public async Task EncryptedPs2Image_OnHen_KeepsTheStartButton() =>
        Assert.Single((await Send(hen: true, File_("Dois.BIN.ENC"))).Playable);

    [Fact]
    public async Task Ps2Warning_LeavesTheScreen_WhenItsGameLeavesTheQueue()
    {
        var queue = Make();
        queue.NotifyOnTv = false;
        queue.AddFiles([File_("Dois.iso", Ps2Image()), File_("leia.zip")]);
        Assert.Equal(2, queue.Rejected.Count);

        await queue.StartCommand.ExecuteAsync(null);

        Assert.True(queue.IsEmpty);
        // The refused file was never in the queue: its line stays until the next addition.
        Assert.Contains("leia.zip", Assert.Single(queue.Rejected));
    }

    [Fact]
    public async Task Ps2Warning_Stays_WhileTheGameIsStillWaiting()
    {
        var queue = Make();
        queue.AddFiles([File_("Dois.iso", Ps2Image())]);
        queue.NotifyOnTv = false;
        _net.Sender.Block = true;
        _net.Sender.Started = new TaskCompletionSource();
        var run = queue.StartCommand.ExecuteAsync(null);
        await _net.Sender.Started.Task;
        queue.Cancel();
        await run;

        Assert.False(queue.IsEmpty);
        Assert.Contains("Dois.iso", Assert.Single(queue.Rejected));
    }

    [Fact]
    public async Task SentTheme_CanBeAppliedFromTheSummary_AfterAYes()
    {
        var queue = Make();
        queue.AddFiles([File_("Meu Tema.p3t")]);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;
        queue.NotifyOnTv = false;
        await queue.StartCommand.ExecuteAsync(null);

        var apply = Assert.Single(summary!.Playable);
        Assert.Equal(string.Format(Strings.Summary_ApplyTheme, "Meu Tema"), apply.Text);

        _dialogs.Answer = false;
        await apply.PlayCommand.ExecuteAsync(null);
        Assert.Empty(_net.Web.Installs);

        _dialogs.Answer = true;
        await apply.PlayCommand.ExecuteAsync(null);
        Assert.Equal(["/dev_hdd0/theme/Meu Tema.p3t"], _net.Web.Installs);
        Assert.Equal(Strings.Summary_ThemeDone, apply.Result);
    }

    [Fact]
    public async Task Packages_HaveNoStartButton()
    {
        var queue = Make();
        queue.AddItems([new QueueItem(@"C:\fila\Jogo.pkg", ItemKind.Package, "K", "Jogo", 1, 1 << 20, ItemClassifier.PackageDir)]);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;
        await queue.StartCommand.ExecuteAsync(null);

        Assert.False(summary!.HasPlayable);
    }
}
