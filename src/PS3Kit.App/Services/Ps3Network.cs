using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PS3Kit.Core.Connect;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.Transfer;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Services;

/// <summary>The real network: webMAN over HTTP, FTP on port 21, and the "o PS3 puxa" server.</summary>
/// <param name="newHttp">Makes the HTTP client for one local address; null = whatever way Windows picks.</param>
/// <param name="card">The id of the network card the person chose, read each time; null = automatic.</param>
/// <param name="ftpLogin">The FTP login the person saved, read each time a send starts; null = anonymous.</param>
public sealed class Ps3Network(Func<IPAddress?, HttpClient> newHttp, Func<FtpLogin?>? ftpLogin = null, Func<string?>? card = null) : IPs3Network
{
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    private readonly ConcurrentDictionary<string, HttpClient> _clients = new();

    public IClock Clock => SystemClock.Instance;

    public IReadOnlyList<NetworkCard> Cards() => NetworkCards.List();

    private NetworkCard? Chosen() => card?.Invoke() is { Length: > 0 } id ? NetworkCards.Pick(NetworkCards.List(), id) : null;

    // One client for each address: the connections a client keeps open belong to the card they were opened on.
    private HttpClient Http(NetworkCard? chosen) => _clients.GetOrAdd(chosen?.Address.ToString() ?? "", _ => newHttp(chosen?.Address));

    private static IReadOnlyList<(IPAddress Address, int PrefixLength)> Local(NetworkCard? chosen) => chosen?.Addresses ?? Discovery.LocalIPv4();

    /// <summary>FTP to the console, with the saved login and through the chosen card.</summary>
    public FluentFtpOps OpenFtp(string ip)
    {
        var login = ftpLogin?.Invoke();
        return new FluentFtpOps(ip, user: login?.User, password: login?.Password, localIp: Chosen()?.Address);
    }

    public async Task<IReadOnlyList<FoundPs3>> ScanAsync(CancellationToken ct)
    {
        var chosen = Chosen();
        var http = Http(chosen);
        var found = await Discovery.ScanAsync(Local(chosen), ip => new WebManClient(http, ip), ct);
        return found.Select(f => new FoundPs3(f.Ip, f.Info)).ToList();
    }

    public async Task<ConnectResult> ConnectAsync(string ip, CancellationToken ct)
    {
        var chosen = Chosen();
        var web = new WebManClient(Http(chosen), ip);
        var info = await web.ProbeAsync(ct);
        var ftpOk = await PortOpenAsync(ip, 21, chosen?.Address, ct);
        // The page answers and FTP does not: webMAN can turn its FTP back on by itself.
        if (info is not null && !ftpOk)
            ftpOk = await FtpRevive.TryAsync(web, () => PortOpenAsync(ip, 21, chosen?.Address, ct), d => Task.Delay(d, ct), ct);
        var pingOk = info is not null || await PingAsync(ip);
        var local = Local(chosen).Select(l => l.Address).ToArray();
        var hints = ConnectionDiagnoser.Diagnose(new DiagnosisInput(ip, local, pingOk, info is not null, ftpOk, null, info?.IsReducedEdition ?? false));
        return new ConnectResult(info is null ? null : web, info, hints);
    }

    public SenderLease CreateSender(Ps3Session session, bool ps3Pulls, SentRegistry registry)
    {
        var ftp = OpenFtp(session.Ip);
        // A folder (a game in folder form) always goes by FTP, file by file; a file goes the way the person chose.
        var byFtp = new FtpSender(ftp, registry.IsOurs, cameFrom: registry.CameFrom);
        if (!ps3Pulls) return new SenderLease(new FolderSender(ftp, registry.IsOurs, byFtp, cameFrom: registry.CameFrom), ftp);
        var server = new LocalFileServer(Chosen()?.Address ?? LocalFileServer.LocalIpFor(IPAddress.Parse(session.Ip)));
        // What the PS3 cannot pull (anything that is not a package) still goes, by FTP.
        var pull = new PullSender(session.Web, ftp, server, registry.IsOurs, cameFrom: registry.CameFrom);
        return new SenderLease(new FolderSender(ftp, registry.IsOurs, new SizeRoutedSender(pull, byFtp), cameFrom: registry.CameFrom), ftp, server);
    }

    private static async Task<bool> PortOpenAsync(string ip, int port, IPAddress? local, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CheckTimeout);
        try
        {
            using var tcp = local is null ? new TcpClient() : new TcpClient(new IPEndPoint(local, 0));
            await tcp.ConnectAsync(ip, port, cts.Token);
            return true;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<bool> PingAsync(string ip)
    {
        try
        {
            using var ping = new Ping();
            return (await ping.SendPingAsync(ip, (int)CheckTimeout.TotalMilliseconds)).Status == IPStatus.Success;
        }
        catch (Exception e) when (e is PingException or ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
