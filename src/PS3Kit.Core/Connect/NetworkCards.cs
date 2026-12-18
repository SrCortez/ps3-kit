using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PS3Kit.Core.Connect;

/// <summary>Uma placa de rede ligada do computador, com os endereços IPv4 dela (pelo menos um).</summary>
/// <param name="Id">Identificador que o Windows dá à placa; é o que se guarda quando a pessoa escolhe uma.</param>
/// <param name="IsVirtual">Placa de programa (VPN, máquina virtual), não um conector de verdade.</param>
public sealed record NetworkCard(string Id, string Name, IReadOnlyList<(IPAddress Address, int PrefixLength)> Addresses,
    bool IsWireless = false, bool IsVirtual = false, bool HasGateway = false)
{
    public IPAddress Address => Addresses[0].Address;
}

public static class NetworkCards
{
    private static readonly string[] VirtualMarks =
        ["virtual", "hyper-v", "vmware", "vpn", "tap-", "tunnel", "wireguard", "wintun", "npcap", "loopback", "bluetooth", "zerotier", "tailscale"];

    internal static bool LooksVirtual(string description) =>
        VirtualMarks.Any(m => description.Contains(m, StringComparison.OrdinalIgnoreCase));

    /// <summary>As placas Ethernet/Wi-Fi ativas com endereço IPv4 (ignora loopback e túneis).</summary>
    public static IReadOnlyList<NetworkCard> List()
    {
        var list = new List<NetworkCard>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT)) continue;
                var ip = nic.GetIPProperties();
                var addresses = ip.UnicastAddresses
                    .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address))
                    .Select(u => (u.Address, u.PrefixLength)).ToList();
                if (addresses.Count == 0) continue;
                list.Add(new NetworkCard(nic.Id, nic.Name, addresses, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                    LooksVirtual(nic.Description), ip.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any))));
            }
            catch (NetworkInformationException)
            {
                // a placa saiu enquanto era lida
            }
        }
        return list;
    }

    /// <summary>A placa escolhida; null = automático, ou a escolhida não está ligada agora.</summary>
    public static NetworkCard? Pick(IReadOnlyList<NetworkCard> cards, string? id) =>
        string.IsNullOrEmpty(id) ? null : cards.FirstOrDefault(c => c.Id == id);
}

/// <param name="CardName">A placa do computador em que o cabo está.</param>
/// <param name="Ps3Address">Endereço livre, na mesma rede, para pôr no PS3.</param>
public sealed record DirectCable(string CardName, string PcAddress, string Ps3Address, string Mask)
{
    /// <summary>
    /// Cabo ligado a algo que não distribui endereços: o Windows dá a si mesmo um 169.254.x.x (máscara 255.255.0.0). É o
    /// que acontece com o PS3 ligado direto no computador. Basta o PS3 receber um endereço dessa mesma rede, então nada
    /// muda na configuração do Windows. O endereço sugerido fica na faixa que a busca do programa percorre.
    /// </summary>
    public static DirectCable? Detect(IReadOnlyList<NetworkCard> cards)
    {
        var card = cards.FirstOrDefault(c => !c.IsVirtual && !c.IsWireless && !c.HasGateway && c.Addresses.All(a => IsLinkLocal(a.Address)));
        if (card is null) return null;
        var b = card.Address.GetAddressBytes();
        var last = b[3] < 254 ? b[3] + 1 : b[3] - 1;
        return new DirectCable(card.Name, card.Address.ToString(), $"{b[0]}.{b[1]}.{b[2]}.{last}", "255.255.0.0");
    }

    private static bool IsLinkLocal(IPAddress a) => a.GetAddressBytes() is [169, 254, ..];
}

/// <summary>HTTP que sai por uma placa só: com VPN ou placa virtual ligada, o Windows pode escolher o caminho errado.</summary>
public static class BoundHttp
{
    public static SocketsHttpHandler Handler(IPAddress local) => new()
    {
        UseProxy = false,   // o PS3 está na rede de casa
        ConnectCallback = async (context, ct) =>
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                socket.Bind(new IPEndPoint(local, 0));
                await socket.ConnectAsync(context.DnsEndPoint, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };
}
