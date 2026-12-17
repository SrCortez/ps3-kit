using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Saves;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class SavesViewModelTests : IDisposable
{
    private const string Save = "/dev_hdd0/home/00000001/savedata/BLUS12345-SAVE00";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-savesvm-" + Guid.NewGuid().ToString("N"));
    private readonly FakeNetwork _net = new();
    private readonly FakeDialogs _dialogs = new() { Answer = true };
    private readonly Files _files = new();
    private bool _queueRunning;

    private sealed class NoShell : IShellService
    {
        public void OpenFolder(string path) { }
        public void OpenPage(string url) { }
    }

    private sealed class Files : ISaveFiles
    {
        public readonly Dictionary<string, byte[]> Content = new() { [Save + "/PARAM.SFO"] = [1, 2], [Save + "/DATA.BIN"] = [7, 7, 7] };
        public readonly List<string> Uploaded = [];
        public bool Fails;
        public TaskCompletionSource? Gate;
        public async Task DownloadAsync(string remotePath, Stream to, CancellationToken ct)
        {
            if (Fails) throw new IOException("caiu");
            if (Gate is { } gate) await gate.Task;
            await to.WriteAsync(Content[remotePath], ct);
        }
        public async Task UploadAsync(Stream from, string remotePath, CancellationToken ct)
        {
            using var m = new MemoryStream();
            await from.CopyToAsync(m, ct);
            Content[remotePath] = m.ToArray();
            Uploaded.Add(remotePath);
        }
        public Task EnsureDirAsync(string dir) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public SavesViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _net.Web.Dirs = new()
        {
            ["/dev_hdd0/home"] = [new("00000001", null, true)],
            ["/dev_hdd0/home/00000001/savedata"] = [new("BLUS12345-SAVE00", null, true, new DateTime(2026, 12, 10, 22, 15, 0))],
            [Save] = [new("PARAM.SFO", 2, false), new("DATA.BIN", 3, false)],
        };
        _net.Web.Page = url =>
        {
            // The details page of a file gives its exact size, as the console does.
            if (url.StartsWith("/stat.ps3", StringComparison.Ordinal))
            {
                var path = Uri.UnescapeDataString(url["/stat.ps3".Length..]);
                var cut = path.LastIndexOf('/');
                var entry = _net.Web.Dirs!.GetValueOrDefault(path[..cut])?.FirstOrDefault(e => e.Name == path[(cut + 1)..]);
                return entry is null ? "" : $"Size: 1 KB ({entry.SizeBytes} bytes)";
            }
            return "<table><tr><td align=top>SUB_TITLE<td>Fase 3</tr><tr><td align=top>TITLE<td>Jogo de Exemplo</tr></table>";
        };
    }

    [Fact]
    public async Task Load_FetchesEachSavesPicture_AfterTheList_AndASaveWithoutOneStaysWithout()
    {
        var vm = new SavesViewModel(_dialogs, new NoShell(), _ => _files, _dir, () => _queueRunning);
        vm.Attach(_net.Session);
        await vm.LoadAsync();
        await vm.Icons;
        Assert.Null(Assert.Single(vm.Rows).Icon);   // the fake console has no ICON0.PNG yet

        _files.Content[Save + "/ICON0.PNG"] = [0x89, 0x50, 0x4E, 0x47];
        await vm.LoadAsync();
        await vm.Icons;
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], Assert.Single(vm.Rows).Icon);

        _files.Content[Save + "/ICON0.PNG"] = new byte[SaveStore.MaxIconBytes + 1];   // not an icon
        await vm.LoadAsync();
        await vm.Icons;
        Assert.Null(Assert.Single(vm.Rows).Icon);

        _files.Fails = true;   // the network fell: the list is there, without pictures, and nothing blows up
        await vm.LoadAsync();
        await vm.Icons;
        Assert.Single(vm.Rows);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private async Task<SavesViewModel> Loaded()
    {
        var vm = new SavesViewModel(_dialogs, new NoShell(), _ => _files, _dir, () => _queueRunning, () => new DateTime(2026, 12, 12, 4, 0, 0));
        vm.Attach(_net.Session);
        await vm.LoadAsync();
        return vm;
    }

    [Fact]
    public async Task Load_ShowsEachSaveWithTheGamesNameAndDate()
    {
        var vm = await Loaded();
        var row = Assert.Single(vm.Rows);
        Assert.Equal("Jogo de Exemplo — Fase 3", row.Name);
        Assert.Equal("10/12/2026 22:15", row.DateText);
        Assert.Contains("00000001", row.Where);
        Assert.Null(vm.Status);
    }

    [Fact]
    public async Task Backup_WritesOneZipPerSave_InTheUsersFolder()
    {
        var vm = await Loaded();
        await vm.Rows[0].BackupCommand.ExecuteAsync(null);

        var zip = Assert.Single(Directory.GetFiles(Path.Combine(_dir, "00000001")));
        Assert.EndsWith("BLUS12345-SAVE00_2026-12-12_040000.zip", zip);
        Assert.Contains("BLUS12345-SAVE00_2026-12-12_040000.zip", vm.Status);
    }

    [Fact]
    public async Task Backup_CopyFails_SaysSo_AndLeavesNoHalfFile()
    {
        _files.Fails = true;
        var vm = await Loaded();
        await vm.Rows[0].BackupCommand.ExecuteAsync(null);

        Assert.Contains("não foi guardado", vm.Status);
        Assert.False(Directory.Exists(Path.Combine(_dir, "00000001")) && Directory.GetFiles(Path.Combine(_dir, "00000001")).Length > 0);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Restore_OverASaveThatIsThere_AsksShowingBothDates_AndANoWritesNothing()
    {
        var vm = await Loaded();
        await vm.Rows[0].BackupCommand.ExecuteAsync(null);
        _dialogs.PickedZip = Directory.GetFiles(Path.Combine(_dir, "00000001"))[0];
        _dialogs.Answer = false;

        await vm.RestoreCommand.ExecuteAsync(null);

        var question = Assert.Single(_dialogs.Questions);
        Assert.Contains("10/12/2026 22:15", question);   // the one on the PS3
        Assert.Contains("12/12/2026 04:00", question);   // when it was kept
        Assert.Empty(_files.Uploaded);
    }

    [Fact]
    public async Task WhileASaveIsCopied_QueueAndPowerButtonsWait_AndClosingAsks()
    {
        var vm = await Loaded();
        await vm.Icons;
        var config = new AppConfig(Path.Combine(_dir, "config.json"));
        var queue = new QueueViewModel(_net, new PS3Kit.Core.Items.SentRegistry(Path.Combine(_dir, "enviados.json")), _dialogs, new NoTaskbar(), new AwakeCounter().Start);
        var console = new ConsoleViewModel(_dialogs, new NoShell(), config, () => queue.IsRunning);
        var main = new MainViewModel(new ConnectViewModel(_net, config, _dialogs), queue, _dialogs, console, saves: vm);
        queue.Attach(_net.Session);
        console.Attach(_net.Session);
        queue.AddItems([new(Path.Combine(_dir, "a.pkg"), PS3Kit.Core.Items.ItemKind.Package, "A", "A", 1, 1, "/dev_hdd0/packages/")]);
        Assert.True(queue.StartCommand.CanExecute(null));

        _files.Gate = new();
        var copy = vm.Rows[0].BackupCommand.ExecuteAsync(null);

        Assert.False(queue.StartCommand.CanExecute(null));
        Assert.Equal(Strings.Reason_SaveCopying, queue.StartDisabledReason);
        Assert.False(console.ShutdownCommand.CanExecute(null));
        Assert.Equal(Strings.Console_SaveCopying, console.ActionDisabledReason);
        _dialogs.Answer = false;
        Assert.False(main.ConfirmClose());
        Assert.Equal(Strings.Close_SaveCopying, Assert.Single(_dialogs.Questions));

        _files.Gate.SetResult();
        await copy;
        Assert.True(queue.StartCommand.CanExecute(null));
        Assert.True(console.ShutdownCommand.CanExecute(null));
        Assert.True(main.ConfirmClose());
    }

    [Fact]
    public async Task Restore_Yes_WritesOnlyInsideTheSavesFolder()
    {
        var vm = await Loaded();
        await vm.Rows[0].BackupCommand.ExecuteAsync(null);
        _dialogs.PickedZip = Directory.GetFiles(Path.Combine(_dir, "00000001"))[0];

        await vm.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(2, _files.Uploaded.Count);
        Assert.All(_files.Uploaded, p => Assert.StartsWith(Save + "/", p));
        Assert.Contains("devolvido", vm.Status);
    }

    [Fact]
    public async Task Restore_SaveOfAUserThisConsoleDoesNotHave_IsRefused()
    {
        var vm = await Loaded();
        await vm.Rows[0].BackupCommand.ExecuteAsync(null);
        _dialogs.PickedZip = Directory.GetFiles(Path.Combine(_dir, "00000001"))[0];
        _net.Web.Dirs!["/dev_hdd0/home"] = [new RemoteEntry("00000002", null, true)];

        await vm.RestoreCommand.ExecuteAsync(null);

        Assert.Empty(_files.Uploaded);
        Assert.Empty(_dialogs.Questions);
        Assert.Contains("00000001", vm.Status);
    }

    [Fact]
    public async Task Restore_AZipThatIsNotASave_IsRefusedWithTheReason()
    {
        var vm = await Loaded();
        var bad = Path.Combine(_dir, "qualquer.zip");
        File.WriteAllText(bad, "nada");
        _dialogs.PickedZip = bad;

        await vm.RestoreCommand.ExecuteAsync(null);

        Assert.Empty(_files.Uploaded);
        Assert.Contains("não foi devolvido", vm.Status);
        // Nothing was copied yet: the person must not be told that half a save may be on the console, nor read library jargon.
        Assert.Contains("Nada foi gravado no PS3", vm.Status);
        Assert.DoesNotContain("Central Directory", vm.Status);
    }

    [Fact]
    public async Task QueueRunning_NothingIsCopied()
    {
        var vm = await Loaded();
        _queueRunning = true;
        vm.QueueStateChanged();

        Assert.False(vm.Rows[0].BackupCommand.CanExecute(null));
        Assert.False(vm.RestoreCommand.CanExecute(null));
    }
}
