using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class LibraryViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-lib-" + Guid.NewGuid().ToString("N"));
    private readonly FakeNetwork _net = new();
    private readonly FakeDialogs _dialogs = new() { Answer = true };
    private readonly SentRegistry _registry;
    private bool _queueRunning;

    public LibraryViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _registry = new SentRegistry(Path.Combine(_dir, "enviados.json"));
        _net.Web.Dirs = new()
        {
            ["/dev_hdd0/game"] = [new("BLUS12345", null, true), new("NPUB12345", null, true)],
            ["/dev_hdd0/PS3ISO"] = [new("Nosso.iso", 3L << 30, false), new("Nosso.jpg", 9, false), new("Alheio.iso", 5L << 30, false)],
            ["/dev_hdd0/packages"] = [new("parado.pkg", 2 << 20, false)],
        };
        _net.Web.Page = url => url.StartsWith("/view.ps3", StringComparison.Ordinal)
            ? (url.Contains("BLUS12345") ? "<table><tr><td align=top>TITLE<td>Jogo de Exemplo</tr></table>" : "")
            : url.StartsWith("/stat.ps3", StringComparison.Ordinal) ? "Size: 11.1 GB (11,885,465,517 bytes)" : "";
        _registry.Add("/dev_hdd0/PS3ISO/Nosso.iso", 3L << 30);
        _registry.Add("/dev_hdd0/PS3ISO/Nosso.jpg", 9);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class Ftp : PS3Kit.Core.Library.IRemoteRename
    {
        public readonly HashSet<string> Existing = [];
        public readonly List<(string, string)> Renamed = [];
        public Task<bool> ExistsAsync(string path) => Task.FromResult(Existing.Contains(path));
        public Task RenameAsync(string from, string to) { Renamed.Add((from, to)); return Task.CompletedTask; }
        public Task EnsureDirAsync(string dir) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private readonly Ftp _ftp = new();

    [Fact]
    public async Task Rename_AsksStartingFromTheNameWithoutExtension_RenamesFileAndCover_AndWhatWasOursStaysOurs()
    {
        var vm = await Loaded();
        _dialogs.Typed = "Novo Nome";

        await Row(vm, "Nosso.iso").RenameCommand.ExecuteAsync(null);

        Assert.Equal("Nosso", Assert.Single(_dialogs.Asked).Initial);
        Assert.Equal([("/dev_hdd0/PS3ISO/Nosso.iso", "/dev_hdd0/PS3ISO/Novo Nome.iso"), ("/dev_hdd0/PS3ISO/Nosso.jpg", "/dev_hdd0/PS3ISO/Novo Nome.jpg")], _ftp.Renamed);
        Assert.False(_registry.IsOurs("/dev_hdd0/PS3ISO/Nosso.iso"));
        Assert.True(_registry.IsOurs("/dev_hdd0/PS3ISO/Novo Nome.iso"));
        Assert.True(_registry.IsOurs("/dev_hdd0/PS3ISO/Novo Nome.jpg"));
        Assert.Contains("Novo Nome.iso", vm.Status);
    }

    [Fact]
    public async Task Rename_BadName_GivingUp_OrNameTaken_ChangesNothing()
    {
        var vm = await Loaded();
        await Row(vm, "Alheio.iso").RenameCommand.ExecuteAsync(null);   // gave up
        _dialogs.Typed = "a/b";
        await Row(vm, "Alheio.iso").RenameCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Library_RenameBadName, vm.Status);
        _dialogs.Typed = "Nosso";
        _ftp.Existing.Add("/dev_hdd0/PS3ISO/Nosso.iso");
        await Row(vm, "Alheio.iso").RenameCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Library_RenameConflict, vm.Status);
        Assert.Empty(_ftp.Renamed);
        Assert.False(_registry.IsOurs("/dev_hdd0/PS3ISO/Alheio.iso"));
    }

    [Fact]
    public async Task Move_OffersOnlyTheOtherDiscFolders_AndMovesToTheChosenOne()
    {
        var vm = await Loaded();
        Assert.False(Row(vm, "parado.pkg").MoveCommand.CanExecute(null));
        Assert.False(Row(vm, "BLUS12345").RenameCommand.CanExecute(null));
        _dialogs.Choice = 0;

        await Row(vm, "Alheio.iso").MoveCommand.ExecuteAsync(null);

        var (_, options) = Assert.Single(_dialogs.Choices);
        Assert.DoesNotContain(Strings.Library_Ps3Iso, options);
        Assert.DoesNotContain(Strings.Library_Packages, options);
        Assert.Equal(Strings.Library_Ps2Iso, options[0]);
        Assert.Equal([("/dev_hdd0/PS3ISO/Alheio.iso", "/dev_hdd0/PS2ISO/Alheio.iso")], _ftp.Renamed);
    }

    [Fact]
    public async Task RenameAndMove_QueueRunning_OrNoFtp_AreNotOffered()
    {
        var vm = await Loaded();
        _queueRunning = true;
        vm.QueueStateChanged();
        Assert.False(Row(vm, "Nosso.iso").RenameCommand.CanExecute(null));
        Assert.False(Row(vm, "Nosso.iso").MoveCommand.CanExecute(null));

        var demo = new LibraryViewModel(_dialogs, _registry, () => false);
        demo.Attach(_net.Session);
        await demo.LoadAsync();
        Assert.False(Row(demo, "Nosso.iso").CanRename);
        Assert.False(Row(demo, "Nosso.iso").CanMove);
    }

    private async Task<LibraryViewModel> Loaded()
    {
        var vm = new LibraryViewModel(_dialogs, _registry, () => _queueRunning, _ => _ftp);
        vm.Attach(_net.Session);
        await vm.LoadAsync();
        await vm.Details;
        return vm;
    }

    private static LibraryRow Row(LibraryViewModel vm, string name) => vm.Sections.SelectMany(s => s.Rows).Single(r => r.Item.Name == name);

    [Fact]
    public async Task Load_ShowsSectionsWithCounts_NamesAndSizesOfGames_AndTheBiggest()
    {
        var vm = await Loaded();

        Assert.Equal(
            ["Jogos e programas instalados (2)", "Imagens de PS3 (2)", "Pacotes parados (não instalados ou já instalados) (1)"],
            vm.Sections.Select(s => s.Title));
        Assert.Equal("Jogo de Exemplo (BLUS12345)", Row(vm, "BLUS12345").Name);
        Assert.Equal("NPUB12345", Row(vm, "NPUB12345").Name);   // no name on the console: the id stays
        Assert.Equal("11,1 GB", Row(vm, "BLUS12345").SizeText);
        Assert.Equal("200,0 GB livres no HD do PS3", vm.FreeText);
        Assert.Equal(5, vm.Biggest.Count);
        Assert.StartsWith("11,1 GB", vm.Biggest[0]);
        Assert.DoesNotContain(_net.Web.Gets, g => g.Contains('?'));   // the SFO page edits the file when asked with "?"
    }

    [Fact]
    public async Task FilesCanBeRemoved_InstalledGamesCannot_AndSayWhy()
    {
        var vm = await Loaded();

        Assert.True(Row(vm, "Nosso.iso").RemoveCommand.CanExecute(null));
        Assert.True(Row(vm, "Alheio.iso").RemoveCommand.CanExecute(null));
        Assert.Equal("", Row(vm, "Alheio.iso").RemoveReason);
        Assert.False(Row(vm, "BLUS12345").RemoveCommand.CanExecute(null));
        Assert.Equal(Strings.Library_GameNotRemovable, Row(vm, "BLUS12345").RemoveReason);
    }

    [Fact]
    public async Task Remove_WhatThisProgramDidNotSend_AsksWithTheStrongerWarning_ThenDeletes()
    {
        var vm = await Loaded();

        await Row(vm, "Alheio.iso").RemoveCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("Alheio.iso", question);
        Assert.Contains("5,0 GB", question);
        Assert.Contains("não foi enviado por este programa", question);
        Assert.Equal(["/dev_hdd0/PS3ISO/Alheio.iso"], _net.Web.Deleted);
        Assert.DoesNotContain(vm.Sections.SelectMany(s => s.Rows), r => r.Item.Name == "Alheio.iso");
    }

    [Fact]
    public async Task Remove_WhatThisProgramDidNotSend_AnswerNo_DeletesNothing()
    {
        _dialogs.Answer = false;
        var vm = await Loaded();
        await Row(vm, "Alheio.iso").RemoveCommand.ExecuteAsync(null);
        Assert.Empty(_net.Web.Deleted);
    }

    [Fact]
    public async Task Remove_InstalledGameFolder_IsRefused_EvenIfSomethingCallsIt()
    {
        var vm = await Loaded();
        var method = typeof(LibraryViewModel).GetMethod("RemoveAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await (Task)method.Invoke(vm, [Row(vm, "BLUS12345")])!;
        Assert.Empty(_net.Web.Deleted);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public async Task Remove_AsksWithNameAndSize_DeletesTheFileAndItsCover_AndReloads()
    {
        var vm = await Loaded();

        await Row(vm, "Nosso.iso").RemoveCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("Nosso.iso", question);
        Assert.Contains("3,0 GB", question);
        Assert.Equal(["/dev_hdd0/PS3ISO/Nosso.iso", "/dev_hdd0/PS3ISO/Nosso.jpg"], _net.Web.Deleted);
        Assert.False(_registry.IsOurs("/dev_hdd0/PS3ISO/Nosso.iso"));
        Assert.DoesNotContain(vm.Sections.SelectMany(s => s.Rows), r => r.Item.Name == "Nosso.iso");
        Assert.Contains("Nosso.iso", vm.Status);
    }

    [Fact]
    public async Task Remove_DiscImage_UpdatesTheWebManGameList()
    {
        var vm = await Loaded();

        await Row(vm, "Nosso.iso").RemoveCommand.ExecuteAsync(null);

        Assert.Equal(1, _net.Web.Refreshes);
        Assert.Contains("Nosso.iso", vm.Status);
    }

    [Fact]
    public async Task Remove_Package_DoesNotTouchTheGameList()
    {
        var vm = await Loaded();

        await Row(vm, "parado.pkg").RemoveCommand.ExecuteAsync(null);

        Assert.Equal(["/dev_hdd0/packages/parado.pkg"], _net.Web.Deleted);
        Assert.Equal(0, _net.Web.Refreshes);
    }

    [Fact]
    public async Task Remove_GameListNotUpdated_SaysTheFileWentAnyway()
    {
        var vm = await Loaded();
        _net.Web.RefreshFails = true;

        await Row(vm, "Nosso.iso").RemoveCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Strings.Library_RemovedNotRefreshed, Row_Name), vm.Status);
    }

    private const string Row_Name = "Nosso.iso";

    [Fact]
    public async Task Remove_AnswerNo_DeletesNothing()
    {
        _dialogs.Answer = false;
        var vm = await Loaded();
        await Row(vm, "Nosso.iso").RemoveCommand.ExecuteAsync(null);
        Assert.Empty(_net.Web.Deleted);
    }

    [Fact]
    public async Task Remove_QueueRunning_IsRefused()
    {
        var vm = await Loaded();
        _queueRunning = true;
        vm.QueueStateChanged();

        Assert.False(Row(vm, "Nosso.iso").RemoveCommand.CanExecute(null));
        await Row(vm, "Nosso.iso").RemoveCommand.ExecuteAsync(null);
        Assert.Empty(_net.Web.Deleted);
    }

    [Fact]
    public async Task Remove_PathOutsideTheContentFolders_IsRefused_EvenIfTheRecordHasIt()
    {
        _registry.Add("/dev_hdd0/home/00000001/savedata/x", 1);
        var odd = new LibraryRow(new PS3Kit.Core.Library.LibraryItem(PS3Kit.Core.Library.LibraryKind.Package, "x", ["/dev_hdd0/home/00000001/savedata/x"], 1, null),
            true, _ => Task.CompletedTask, () => true);
        var vm = await Loaded();
        vm.Sections[0].Rows.Add(odd);

        // The screen's own remove (not the row's stub) is what holds the lock: reach it through a row built by the screen.
        var method = typeof(LibraryViewModel).GetMethod("RemoveAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await (Task)method.Invoke(vm, [odd])!;

        Assert.Empty(_net.Web.Deleted);
        Assert.Empty(_dialogs.Questions);
    }

    [Fact]
    public async Task Ps3Silent_SaysSo_AndKeepsWhatWasOnTheScreen()
    {
        var vm = await Loaded();
        _net.Web.Silent = true;

        await vm.LoadAsync();

        Assert.Equal(Strings.Library_NoAnswer, vm.Status);
        Assert.Equal(3, vm.Sections.Count);
    }

    [Fact]
    public async Task LeavingTheScreen_StopsAskingTheConsole()
    {
        var vm = new LibraryViewModel(_dialogs, _registry, () => false);
        vm.Attach(_net.Session);
        var asked = 0;
        var page = _net.Web.Page;
        _net.Web.Page = url => { if (++asked == 1) vm.Leave(); return page(url); };

        await vm.LoadAsync();
        await vm.Details;

        Assert.Equal(1, asked);
        Assert.All(vm.Sections.SelectMany(s => s.Rows), r => Assert.False(r.IsMeasuring));
    }
}
