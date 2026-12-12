using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Connect;

/// <summary>Procura o PS3 na rede local: quem responder ao /cpursx.ps3 do webMAN é um PS3.</summary>
public static class Discovery
{
    public const int Parallelism = 64;
    public static readonly TimeSpan PerHostTimeout = TimeSpan.FromSeconds(1.5);

    /// <summary>Varre a /24 de cada endereço (mesmo que a máscara real seja maior), sem o próprio endereço.</summary>
    public static async Task<IReadOnlyList<(string Ip, WebManInfo Info)>> ScanAsync(
        IEnumerable<(IPAddress Address, int PrefixLength)> localIPv4, Func<string, IWebMan> factory, CancellationToken ct)
    {
        var own = new HashSet<string>();
        var ordered = new List<string>();
        foreach (var (address, _) in localIPv4)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork) continue;
            own.Add(address.ToString());
            var b = address.GetAddressBytes();
            for (var host = 1; host <= 254; host++)
            {
                var ip = $"{b[0]}.{b[1]}.{b[2]}.{host}";
                if (!ordered.Contains(ip)) ordered.Add(ip);
            }
        }
        ordered.RemoveAll(own.Contains);

        var found = new ConcurrentBag<(string Ip, WebManInfo Info)>();
        await Parallel.ForEachAsync(ordered,
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = ct },
            async (ip, token) =>
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                cts.CancelAfter(PerHostTimeout);
                try
                {
                    var info = await factory(ip).ProbeAsync(cts.Token).ConfigureAwait(false);
                    if (info is not null) found.Add((ip, info));
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // sem resposta, recusado ou estourou 1,5 s: não é um PS3
                }
            }).ConfigureAwait(false);

        return found.OrderBy(f => f.Ip, StringComparer.Ordinal).ToList();
    }

    /// <summary>Endereços IPv4 das placas Ethernet/Wi-Fi ativas (ignora loopback e túneis).</summary>
    public static IReadOnlyList<(IPAddress Address, int PrefixLength)> LocalIPv4()
    {
        var list = new List<(IPAddress, int)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT)) continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ua.Address)) continue;
                list.Add((ua.Address, ua.PrefixLength));
            }
        }
        return list;
    }
}
