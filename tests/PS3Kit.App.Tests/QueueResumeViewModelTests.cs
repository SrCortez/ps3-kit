using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;

namespace PS3Kit.App.Tests;

/// <summary>The queue kept on disk, seen from the screen: the question after connecting, and starting again without redoing.</summary>
[Collection(SharedRecords.Name)]
public sealed class QueueResumeViewModelTests : IDisposable
{
    private const long Gb = 1024L * 1024 * 1024;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-resume-vm-" + Guid.NewGuid().ToString("N"));
    private readonly SynchronizationContext? _saved = SynchronizationContext.Current;
    private readonly FakeNetwork _net = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly QueueJournal _journal;

    public QueueResumeViewModelTests()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        PS3Kit.App.Errors.SendLog.UseFolderForTests(_dir);
        PS3Kit.App.Errors.ErrorLog.UseFolderForTests(_dir);
        Directory.CreateDirectory(_dir);
        _journal = new QueueJournal(Path.Combine(_dir, "fila.json"));
    }

    public void Dispose()
    {
        SynchronizationContext.SetSynchronizationContext(_saved);
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private QueueViewModel Make() =>
        new(_net, new SentRegistry(Path.Combine(_dir, "enviados.json")), _dialogs, new NoTaskbar(), new AwakeCounter().Start, _journal);

    /// <summary>A part whose file really exists (a part still to be sent needs it).</summary>
    private QueueItem Pkg(string title, int part)
    {
        var path = Path.Combine(_dir, $"{part} - {title}.pkg");
        File.WriteAllBytes(path, [1]);
        return new QueueItem(path, ItemKind.Package, "KEY-" + title, title, part, 2 * Gb, ItemClassifier.PackageDir);
    }

    private QueueItem PkgWithId(string title, string contentId)
    {
        var item = Pkg(title, 1);
        var header = new byte[256];
        header[0] = 0x7F; header[1] = (byte)'P'; header[2] = (byte)'K'; header[3] = (byte)'G';
        System.Text.Encoding.ASCII.GetBytes(contentId).CopyTo(header, 0x30);
        File.WriteAllBytes(item.LocalPath, header);
        return item;
    }

    [Fact]
    public async Task GameWhoseFolderIsOnThePs3_GetsARemark_OthersDoNot()
    {
        _net.Web.GameFolders = ["BLUS12345", "PKGLAUNCH"];
        var queue = Make();
        queue.Attach(_net.Session);
        await queue.InstalledCheck;

        queue.AddItems([PkgWithId("Tem", "UP0001-BLUS12345_00-0000000000000000"), PkgWithId("Novo", "UP0001-BLES99999_00-0000000000000000")]);

        Assert.Contains("BLUS12345", queue.Games.Single(g => g.Title == "Tem").Note);
        Assert.Null(queue.Games.Single(g => g.Title == "Novo").Note);
    }

    [Fact]
    public void FileCard_ShowsFamilyAndId_AndWarnsWhenTheFileIsShorterThanItsHeaderSays()
    {
        var item = Pkg("Cortado", 1);
        var header = new byte[512];
        header[0] = 0x7F; header[1] = (byte)'P'; header[2] = (byte)'K'; header[3] = (byte)'G';
        System.Text.Encoding.ASCII.GetBytes("UP0001-BLUS12345_00-0000000000000000").CopyTo(header, 0x30);
        header[0x0B] = 0x01; header[0x0A] = 0x01;   // metadata at 0x101..: keep it simple, at 0x0100
        header[0x0B] = 0x00;
        header[0x0F] = 1;                             // one entry
        header[0x1F] = 0x10; header[0x1E] = 0x27;     // declares 10 000 bytes; the file has 512
        header[0x103] = 2; header[0x107] = 4; header[0x10B] = 5;
        File.WriteAllBytes(item.LocalPath, header);
        var queue = Make();
        queue.Attach(_net.Session);

        queue.AddItems([item with { SizeBytes = 512 }]);

        var game = Assert.Single(queue.Games);
        Assert.Equal("pacote de jogo ou programa · BLUS12345", game.KindText);
        Assert.Contains("1 - Cortado.pkg", game.TruncatedText);
    }

    [Fact]
    public async Task GameListUnreadable_NoRemarkAtAll()
    {
        var queue = Make();   // GameFolders null: the listing fails
        queue.Attach(_net.Session);
        await queue.InstalledCheck;
        queue.AddItems([PkgWithId("Tem", "UP0001-BLUS12345_00-0000000000000000")]);

        Assert.Null(Assert.Single(queue.Games).Note);
    }

    [Fact]
    public void NoSavedQueue_AsksNothing()
    {
        Make().Attach(_net.Session);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public void SavedQueue_Yes_PutsWhatIsLeftBackInTheList()
    {
        var one = Pkg("Jogo", 1);
        var two = Pkg("Jogo", 2);
        _journal.Begin([one, two]);
        _journal.Set(one, JournalPhase.Done, "1 - Jogo.pkg");
        _dialogs.Answer = true;

        var queue = Make();
        queue.Attach(_net.Session);

        Assert.Contains("faltam 1 arquivo(s), de 1 item(ns)", Assert.Single(_dialogs.Questions));
        Assert.Equal("2 - Jogo.pkg", Path.GetFileName(Assert.Single(Assert.Single(queue.Games).Parts).Item.LocalPath));
    }

    [Fact]
    public void SavedQueue_No_ForgetsIt()
    {
        _journal.Begin([Pkg("Jogo", 1)]);
        _dialogs.Answer = false;

        var queue = Make();
        queue.Attach(_net.Session);

        Assert.True(queue.IsEmpty);
        Assert.Empty(new QueueJournal(Path.Combine(_dir, "fila.json")).Load());
    }

    [Fact]
    public void SavedQueue_FileMoved_IsRefusedWithAReason_ButSentPartStillComesBack()
    {
        var toSend = Pkg("Sumiu", 1);
        var sent = Pkg("Enviado", 1);
        _journal.Begin([toSend, sent]);
        _journal.Set(sent, JournalPhase.InstallRequested, "1 - Enviado.pkg");
        File.Delete(toSend.LocalPath);
        File.Delete(sent.LocalPath);
        _dialogs.Answer = true;

        var queue = Make();
        queue.Attach(_net.Session);

        Assert.Equal("Enviado", Assert.Single(queue.Games).Title);
        Assert.Contains("1 - Sumiu.pkg", Assert.Single(queue.Rejected));
    }

    [Fact]
    public void ClearingTheList_ForgetsTheSavedQueue()
    {
        _journal.Begin([Pkg("Jogo", 1)]);
        _dialogs.Answer = true;
        var queue = Make();
        queue.Attach(_net.Session);

        queue.ClearCommand.Execute(null);

        Assert.Empty(new QueueJournal(Path.Combine(_dir, "fila.json")).Load());
    }

    [Fact]
    public async Task Resume_PartThePs3FinishedAlone_IsDone_WithoutSendingOrInstalling()
    {
        // Closed while part 1 was installing; the PS3 finished and deleted the package meanwhile.
        var one = Pkg("Jogo", 1);
        _journal.Begin([one]);
        _journal.Set(one, JournalPhase.InstallRequested, "1 - Jogo.pkg");
        _dialogs.Answer = true;
        var queue = Make();
        queue.Attach(_net.Session);
        SummaryViewModel? summary = null;
        queue.Finished += s => summary = s;

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Equal(["Jogo"], summary!.Done);
        Assert.Empty(_net.Sender.Sent);
        Assert.Empty(_net.Web.Installs);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public async Task QueueKeptForAnotherConsole_IsNotTakenForInstalledHere()
    {
        // The same file, sent to console A and being installed there; now it goes to console B, which has nothing of it.
        var one = Pkg("Jogo", 1);
        _journal.UseConsole("aaaaaaaaaaaa");
        _journal.Begin([one]);
        _journal.Set(one, JournalPhase.InstallRequested, "1 - Jogo.pkg");
        var queue = Make();
        queue.Attach(_net.Session with { Info = _net.Session.Info with { ConsoleId = "bbbbbbbbbbbb" } });
        queue.AddItems([one]);

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Single(_net.Sender.Sent);
        Assert.Single(_net.Web.Installs);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public async Task StoppedWhileInstalling_ThenStartedAgain_WatchesBeforeAskingAgain()
    {
        var queue = Make();
        queue.Attach(_net.Session);
        queue.AddItems([Pkg("Jogo", 1)]);
        _net.Web.OnInstall = queue.Cancel;   // the person stops the queue right after the install is asked for

        await queue.StartCommand.ExecuteAsync(null);
        Assert.Single(_net.Web.Installs);
        Assert.Single(queue.Games);   // still in the list
        _net.Web.OnInstall = null;
        var restartedAt = _net.Clock.Now;

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Equal(["1 - Jogo.pkg"], _net.Sender.Sent);   // not sent twice
        Assert.Equal(2, _net.Web.Installs.Count);            // asked again only because the PS3 stood still...
        Assert.True(_net.Web.InstallTimes[1] - restartedAt >= InstallMonitor.ResumeQuiet);   // ...for five minutes
    }

    [Fact]
    public async Task Ps3SilentWhenCheckingTheSavedQueue_NothingStarts_NothingIsLost()
    {
        var one = Pkg("Jogo", 1);
        _journal.Begin([one]);
        _journal.Set(one, JournalPhase.InstallRequested, "1 - Jogo.pkg");
        _dialogs.Answer = true;
        var queue = Make();
        queue.Attach(_net.Session);
        _net.Web.Silent = true;

        await queue.StartCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Resume_Ps3Silent, queue.Notice);
        Assert.Single(queue.Games);
        Assert.True(new QueueJournal(Path.Combine(_dir, "fila.json")).HasUnfinished);
    }

    [Fact]
    public void QueueKeptForAnotherConsole_IsNotOfferedHere()
    {
        _journal.UseConsole("aaaaaaaaaaaa");
        _journal.Begin([Pkg("Jogo", 1)]);
        var queue = Make();

        queue.Attach(new PS3Kit.App.Services.Ps3Session("192.168.0.60", _net.Web, new PS3Kit.Core.WebMan.WebManInfo("1.47", "4.92", 200, ConsoleId: "bbbbbbbbbbbb"), []));

        Assert.Empty(_dialogs.Questions);
        Assert.True(queue.IsEmpty);
    }
}
