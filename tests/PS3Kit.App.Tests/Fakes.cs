using PS3Kit.App.Errors;
using PS3Kit.App.Progress;
using PS3Kit.App.Services;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

internal sealed class InstantClock : IClock
{
    public DateTimeOffset Now { get; private set; } = new(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
    public Task Delay(TimeSpan delay, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Now += delay; return Task.CompletedTask; }
}

/// <summary>A PS3 that keeps every package in packages/ forever (so the install never ends: the queue skips it).</summary>
internal sealed class StuckWebMan : IWebMan
{
    public IClock? Clock;
    public bool Silent;
    /// <summary>When set, the whole console: what each folder lists (a folder not here answers 404).</summary>
    public Dictionary<string, RemoteEntry[]>? Dirs;
    public readonly List<string> Deleted = [];
    /// <summary>With this on, an install ends at once (the package leaves packages/), except for names with "Travado".</summary>
    public bool Finishes;
    /// <summary>Folders in /dev_hdd0/game/; null = the listing fails.</summary>
    public List<string>? GameFolders;
    public readonly List<DateTimeOffset> InstallTimes = [];
    public readonly HashSet<string> Packages = new(StringComparer.Ordinal);
    public Task<WebManInfo?> ProbeAsync(CancellationToken ct) => Task.FromResult<WebManInfo?>(new WebManInfo("1.47", "4.92", 200));
    public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) =>
        Silent ? throw new WebManUnreachableException("off")
        : Dirs is not null ? (Dirs.TryGetValue(dir, out var listed)
            ? Task.FromResult<IReadOnlyList<RemoteEntry>>(listed.Where(e => !Deleted.Contains(dir + "/" + e.Name)).ToList())
            : throw new WebManUnreachableException("webMAN respondeu 404", statusCode: 404))
        : dir == InstallQueue.GameDirRoot && GameFolders is not null
            ? Task.FromResult<IReadOnlyList<RemoteEntry>>(GameFolders.Select(n => new RemoteEntry(n, null, true)).ToList())
        : dir == ItemClassifier.PackageDir
            ? Task.FromResult<IReadOnlyList<RemoteEntry>>(Packages.Select(n => new RemoteEntry(n, 1, false)).ToList())
            : throw new WebManUnreachableException("404");
    public readonly List<string> Installs = [];
    public Action? OnInstall;
    public Task InstallAsync(string remotePath, CancellationToken ct) { Installs.Add(remotePath); if (Clock is not null) InstallTimes.Add(Clock.Now);
        var name = Path.GetFileName(remotePath);
        if (Finishes && !name.Contains("Travado", StringComparison.Ordinal)) Packages.Remove(name);
        OnInstall?.Invoke(); return Task.CompletedTask; }
    public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => Task.CompletedTask;
    public readonly List<string> Gets = [];
    public Func<string, string> Page = _ => "";
    public Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
    {
        if (Silent) throw new WebManUnreachableException("off");
        Gets.Add(pathAndQuery);
        return Task.FromResult(Page(pathAndQuery));
    }
    public int Refreshes;
    public bool RefreshFails;
    public Task RefreshAsync(CancellationToken ct)
    {
        if (RefreshFails) throw new WebManUnreachableException("off");
        Refreshes++;
        return Task.CompletedTask;
    }
    public Task DeleteAsync(string remotePath, CancellationToken ct)
    {
        if (Silent) throw new WebManUnreachableException("off");
        Deleted.Add(remotePath);
        return Task.CompletedTask;
    }
}

/// <summary>Sends at once, or, with <see cref="Block"/>, waits until the run is cancelled.</summary>
internal sealed class FakeSender(StuckWebMan web) : ISender
{
    public TaskCompletionSource? Started;
    public readonly List<string> Sent = [];
    public bool Block;
    /// <summary>Reported once, before blocking or finishing.</summary>
    public SendProgress? Report;

    public async Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
    {
        if (Report != null) p.Report(Report);
        Started?.TrySetResult();
        if (Block) await Task.Delay(Timeout.Infinite, ct);
        var name = Path.GetFileName(localPath);
        web.Packages.Add(name);
        Sent.Add(name);
        return name;
    }
}

internal sealed class FakeNetwork : IPs3Network
{
    public readonly StuckWebMan Web = new();
    public readonly FakeSender Sender;
    public FakeNetwork() { Sender = new FakeSender(Web); Web.Clock = Clock; }
    public IClock Clock { get; } = new InstantClock();
    public bool? LastPullMode;

    public Task<IReadOnlyList<FoundPs3>> ScanAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FoundPs3>>([]);
    public Task<ConnectResult> ConnectAsync(string ip, CancellationToken ct) => Task.FromResult(new ConnectResult(Web, new WebManInfo("1.47", "4.92", 200), []));
    public SenderLease CreateSender(Ps3Session session, bool ps3Pulls, SentRegistry registry)
    {
        LastPullMode = ps3Pulls;
        return new SenderLease(Sender);
    }

    public Ps3Session Session => new("192.168.0.50", Web, new WebManInfo("1.47", "4.92", 200), []);
}

internal sealed class FakeDialogs : IDialogService
{
    public readonly List<string> Questions = [];
    public bool Answer;
    public bool Confirm(string message) { Questions.Add(message); return Answer; }
    public int? Choice;
    public readonly List<(string Message, IReadOnlyList<string> Options)> Choices = [];
    public int? Choose(string message, IReadOnlyList<string> options) { Choices.Add((message, options)); return Choice; }
    public void ShowError(ErrorInfo info) => throw new InvalidOperationException("unexpected error window: " + info.Details);
    public string? Typed;
    public readonly List<(string Message, string Initial)> Asked = [];
    public string? AskText(string message, string initial, int maxLength) { Asked.Add((message, initial)); return Typed; }
    public IReadOnlyList<string> Picked = [];
    public string? PickedFolder;
    public string? PickFolder(string? title = null) => PickedFolder;
    public string? PickedZip;
    public string? PickSaveZip(string folder) => PickedZip;
    public IReadOnlyList<string> PickFiles(string? title = null) => Picked;
    public void ShowFaq() { }
    public void ShowAbout() { }
}

internal sealed class NoTaskbar : ITaskbarProgress
{
    public void Set(TaskbarState state, double value01) { }
    public void Clear() { }
}

internal sealed class AwakeCounter
{
    public int Active;
    public IDisposable Start() { Active++; return new Release(this); }
    private sealed class Release(AwakeCounter c) : IDisposable { public void Dispose() => c.Active--; }
}
