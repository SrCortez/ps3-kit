using System.Net;
using PS3Kit.Core.Connect;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Connect;

public class DiscoveryTests
{
    private sealed class FakeWebMan(string ip, Func<string, Task<WebManInfo?>> probe) : IWebMan
    {
        public Task<WebManInfo?> ProbeAsync(CancellationToken ct) => probe(ip);
        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) => throw new NotSupportedException();
        public Task InstallAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => throw new NotSupportedException();
        public Task RefreshAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct) => Task.FromResult("");
    }

    private static readonly (IPAddress, int)[] Nic = { (IPAddress.Parse("192.168.1.20"), 24) };

    [Fact]
    public async Task Scan_FindsOnlyWebManHosts()
    {
        var info = new WebManInfo("1.47.50", "4.90", 100);
        var probed = new System.Collections.Concurrent.ConcurrentBag<string>();
        IWebMan Factory(string ip) => new FakeWebMan(ip, async i =>
        {
            probed.Add(i);
            await Task.Yield();
            if (i == "192.168.1.50") return info;
            if (i == "192.168.1.60") throw new WebManUnreachableException("recusado");
            return null;
        });

        var found = await Discovery.ScanAsync(Nic, Factory, CancellationToken.None);

        var one = Assert.Single(found);
        Assert.Equal("192.168.1.50", one.Ip);
        Assert.Equal(info, one.Info);
        Assert.Equal(253, probed.Count); // 1..254 menos o próprio
        Assert.DoesNotContain("192.168.1.20", probed);
    }

    [Fact]
    public async Task Scan_CapsAtSlash24_AndDedupesSharedSubnets()
    {
        var probed = new System.Collections.Concurrent.ConcurrentBag<string>();
        IWebMan Factory(string ip) => new FakeWebMan(ip, i => { probed.Add(i); return Task.FromResult<WebManInfo?>(null); });
        var nics = new[] { (IPAddress.Parse("10.0.5.9"), 16), (IPAddress.Parse("10.0.5.30"), 24) };

        await Discovery.ScanAsync(nics, Factory, CancellationToken.None);

        Assert.Equal(252, probed.Count);
        Assert.All(probed, ip => Assert.StartsWith("10.0.5.", ip));
        Assert.DoesNotContain("10.0.5.9", probed);
        Assert.DoesNotContain("10.0.5.30", probed);
    }

    [Fact]
    public async Task Scan_SlowHostIsCutAtTimeout()
    {
        // sonda que só termina se cancelada: o timeout por host precisa cancelar
        var started = DateTime.UtcNow;
        var found = await Discovery.ScanAsync(Nic, ip => new HangingWebMan(), CancellationToken.None);
        Assert.Empty(found);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(20));
    }

    private sealed class HangingWebMan : IWebMan
    {
        public async Task<WebManInfo?> ProbeAsync(CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); return null; }
        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) => throw new NotSupportedException();
        public Task InstallAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => throw new NotSupportedException();
        public Task RefreshAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct) => Task.FromResult("");
    }
}
