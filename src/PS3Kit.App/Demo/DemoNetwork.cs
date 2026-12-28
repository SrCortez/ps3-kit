using System.Diagnostics;
using PS3Kit.App.Services;
using PS3Kit.Core.Connect;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Demo;

/// <summary>
/// The <c>--demo</c> mode: a PS3 that exists only inside the program, so the screens can be seen without a console or a network.
/// Time runs <see cref="Speed"/> times faster than the clock on the wall, so a 15-minute stall takes 15 seconds.
/// </summary>
public sealed class DemoNetwork : IPs3Network
{
    public const string Ip = "192.168.0.50";
    public const double Speed = 60;

    private readonly DemoClock _clock = new(Speed);
    private readonly FakeWebMan _web;

    public DemoNetwork() => _web = new FakeWebMan(_clock);

    public IClock Clock => _clock;

    public double TimeScale => Speed;

    public async Task<IReadOnlyList<FoundPs3>> ScanAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), ct);
        return [new FoundPs3(Ip, await _web.ProbeAsync(ct) ?? throw new InvalidOperationException("demo"))];
    }

    public async Task<ConnectResult> ConnectAsync(string ip, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        if (ip != Ip) return new ConnectResult(null, null, [Hint.GuestOrIsolation, Hint.WebManNotLoaded]);
        return new ConnectResult(_web, await _web.ProbeAsync(ct), []);
    }

    public SenderLease CreateSender(Ps3Session session, bool ps3Pulls, SentRegistry registry) =>
        new(new FakeSender(_clock, _web, ps3Pulls ? 6 : 2.5));

    /// <summary>A queue to look at: a game in two parts, one that stands still (and is skipped), a theme, and a split ISO.</summary>
    public static IReadOnlyList<QueueItem> SampleItems()
    {
        const long Gb = 1024L * 1024 * 1024;
        const string Folder = @"C:\Demo\";
        var (game, stuck, theme) = Language.Current switch
        {
            Language.English => ("Sample Game", "Stuck Game", "Blue Theme"),
            Language.Spanish => ("Juego de ejemplo", "Juego atascado", "Tema azul"),
            _ => ("Jogo de Exemplo", "Jogo Travado", "Tema Azul"),
        };
        return
        [
            new(Folder + $"1 - {game}.pkg", ItemKind.Package, "EP0000-DEMO00001_00-0000000000000001", game, 1, 3 * Gb / 2, ItemClassifier.PackageDir),
            new(Folder + $"2 - {game}.pkg", ItemKind.Package, "EP0000-DEMO00001_00-0000000000000001", game, 2, 6 * Gb / 5, ItemClassifier.PackageDir),
            new(Folder + $"{stuck}.pkg", ItemKind.Package, "EP0000-DEMO00002_00-0000000000000002", stuck, 1, 4 * Gb / 5, ItemClassifier.PackageDir),
            new(Folder + $"{theme}.p3t", ItemKind.Theme, theme, theme, 1, 12L * 1024 * 1024, ItemClassifier.ThemeDir),
        ];
    }

    private sealed class DemoClock(double speed) : IClock
    {
        private readonly DateTimeOffset _start = DateTimeOffset.Now;
        private readonly Stopwatch _watch = Stopwatch.StartNew();

        public DateTimeOffset Now => _start + _watch.Elapsed * speed;

        public Task Delay(TimeSpan delay, CancellationToken ct) => Task.Delay(delay / speed, ct);
    }

    /// <summary>webMAN of the demo: a sent package vanishes two minutes after "install", except the one that stands still.</summary>
    private sealed class FakeWebMan(IClock clock) : IWebMan
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, long> _packages = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTimeOffset> _installs = new(StringComparer.Ordinal);
        private double _freeGb = 182.4;

        public void Received(string dir, string name, long size)
        {
            lock (_gate)
            {
                if (dir == ItemClassifier.PackageDir) _packages[name] = size;
                _freeGb -= size / (1024d * 1024 * 1024);
            }
        }

        private void Tick()
        {
            foreach (var (path, started) in _installs.ToList())
            {
                var name = Path.GetFileName(path);
                if (name is "Jogo Travado.pkg" or "Stuck Game.pkg" or "Juego atascado.pkg" || clock.Now - started < TimeSpan.FromMinutes(2)) continue;
                _packages.Remove(name);
                _installs.Remove(path);
            }
        }

        public Task<WebManInfo?> ProbeAsync(CancellationToken ct)
        {
            lock (_gate) { Tick(); return Task.FromResult<WebManInfo?>(new WebManInfo("1.47.50e", "4.92 HEN", Math.Round(_freeGb, 1), "Full")); }
        }

        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct)
        {
            lock (_gate)
            {
                Tick();
                if (dir != ItemClassifier.PackageDir) throw new WebManUnreachableException("404");
                return Task.FromResult<IReadOnlyList<RemoteEntry>>(_packages.Select(p => new RemoteEntry(p.Key, p.Value, false)).ToList());
            }
        }

        public Task InstallAsync(string remotePath, CancellationToken ct)
        {
            lock (_gate) _installs[remotePath] = clock.Now;
            return Task.CompletedTask;
        }

        public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => Task.CompletedTask;
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
        {
            if (!pathAndQuery.StartsWith("/cpursx.ps3", StringComparison.Ordinal)) return Task.FromResult("");
            lock (_gate)
            {
                Tick();
                var busy = _installs.Count > 0 ? "<font>Status:  Installing PKG</font>" : "";
                return Task.FromResult(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{busy}<a>CPU: 56°C (MAX: 67°C)<br>RSX: 58°C</a><a href=\"/dev_hdd0\">HDD:  {_freeGb:0.0} GB Free</a><a>Fan:  32% (0x52)</a><a><label title=\"Startup\"></label> 01:12:40</a>"));
            }
        }
        public Task RefreshAsync(CancellationToken ct) => Task.CompletedTask;
        public Task DeleteAsync(string remotePath, CancellationToken ct)
        {
            lock (_gate)
            {
                _installs.Remove(remotePath);
                if (_packages.Remove(Path.GetFileName(remotePath), out var size)) _freeGb += size / (1024d * 1024 * 1024);
            }
            return Task.CompletedTask;
        }
    }

    /// <summary>Sends nothing: the size grows at <c>mbps</c> MB/s of demo time.</summary>
    private sealed class FakeSender(IClock clock, FakeWebMan web, double mbps) : ISender
    {
        public async Task<string> SendAsync(string localPath, string remoteDir, IProgress<SendProgress> p, CancellationToken ct, Action<string>? nameChosen = null)
        {
            var total = SizeOf(localPath);
            var rate = mbps * 1024 * 1024 * (0.9 + Random.Shared.NextDouble() * 0.2);
            var step = TimeSpan.FromSeconds(2);
            long sent = 0;
            while (sent < total)
            {
                await clock.Delay(step, ct);
                sent = Math.Min(total, sent + (long)(rate * step.TotalSeconds));
                p.Report(new SendProgress(sent, total, rate));
            }
            var name = Path.GetFileName(localPath);
            web.Received(remoteDir, name, total);
            return name;
        }

        private static long SizeOf(string path) =>
            SampleItems().FirstOrDefault(i => i.LocalPath == path)?.SizeBytes ?? 1024L * 1024 * 1024;
    }
}
