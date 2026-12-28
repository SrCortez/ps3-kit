using PS3Kit.Core.Connect;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Services;

/// <summary>A PS3 found on the network.</summary>
public sealed record FoundPs3(string Ip, WebManInfo Info);

/// <summary>The answer to "connect to this address": the console (when webMAN answered) and the diagnosis hints.</summary>
public sealed record ConnectResult(IWebMan? Web, WebManInfo? Info, IReadOnlyList<Hint> Hints);

/// <summary>A connected PS3: the address, the webMAN client and what it said about itself.</summary>
public sealed record Ps3Session(string Ip, IWebMan Web, WebManInfo Info, IReadOnlyList<Hint> Hints);

/// <summary>The sender for one run of the queue and what has to be closed after it.</summary>
public sealed class SenderLease(ISender sender, params object?[] owned) : IAsyncDisposable
{
    public ISender Sender => sender;

    public async ValueTask DisposeAsync()
    {
        foreach (var o in owned)
        {
            if (o is IAsyncDisposable a) await a.DisposeAsync();
            else if (o is IDisposable d) d.Dispose();
        }
    }
}

/// <summary>Everything the screens ask of the network; the demo mode (<c>--demo</c>) swaps it for a console of its own.</summary>
public interface IPs3Network
{
    IClock Clock { get; }

    /// <summary>How many times faster than the wall clock this network runs: 1, except in the demo.</summary>
    double TimeScale => 1;

    /// <summary>The network cards that are on, for the person to choose one; empty where there is nothing to choose (the demo).</summary>
    IReadOnlyList<NetworkCard> Cards() => [];

    Task<IReadOnlyList<FoundPs3>> ScanAsync(CancellationToken ct);

    Task<ConnectResult> ConnectAsync(string ip, CancellationToken ct);

    /// <summary>FTP by default; with <paramref name="ps3Pulls"/> the PS3 downloads from a small server on this PC.</summary>
    SenderLease CreateSender(Ps3Session session, bool ps3Pulls, SentRegistry registry);
}
