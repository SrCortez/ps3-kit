using System.Net;
using System.Net.Sockets;
using PS3Kit.Core.Connect;
using PS3Kit.Core.Transfer;

namespace PS3Kit.Core.Tests.Connect;

public class NetworkCardsTests
{
    private static NetworkCard Card(string id, string ip, bool wireless = false, bool isVirtual = false, bool gateway = false) =>
        new(id, "Placa " + id, [(IPAddress.Parse(ip), 16)], wireless, isVirtual, gateway);

    [Fact]
    public void Pick_FindsTheChosenOne_AndFallsBackToAutomatic()
    {
        NetworkCard[] cards = [Card("a", "192.168.1.20"), Card("b", "10.0.0.5")];
        Assert.Equal("b", NetworkCards.Pick(cards, "b")!.Id);
        Assert.Null(NetworkCards.Pick(cards, "sumiu"));
        Assert.Null(NetworkCards.Pick(cards, null));
    }

    [Theory]
    [InlineData("Hyper-V Virtual Ethernet Adapter", true)]
    [InlineData("TAP-Windows Adapter V9", true)]
    [InlineData("Realtek PCIe GbE Family Controller", false)]
    [InlineData("Intel(R) Wi-Fi 6 AX200 160MHz", false)]
    public void VirtualCards_AreTold(string description, bool expected) => Assert.Equal(expected, NetworkCards.LooksVirtual(description));

    [Theory]
    [InlineData("169.254.10.20", "169.254.10.21")]
    [InlineData("169.254.10.254", "169.254.10.253")]
    public void DirectCable_GivesThePs3AnAddressTheSearchReaches(string pc, string ps3)
    {
        var d = DirectCable.Detect([Card("wifi", "192.168.1.20", wireless: true, gateway: true), Card("cabo", pc)]);
        Assert.Equal(new DirectCable("Placa cabo", pc, ps3, "255.255.0.0"), d);
    }

    [Fact]
    public void DirectCable_IsNotSeenInOrdinaryNetworks()
    {
        Assert.Null(DirectCable.Detect([Card("a", "192.168.1.20", gateway: true)]));
        Assert.Null(DirectCable.Detect([Card("a", "169.254.1.2", isVirtual: true)]));
        Assert.Null(DirectCable.Detect([Card("a", "169.254.1.2", wireless: true)]));
        Assert.Null(DirectCable.Detect([]));
    }

    [Fact]
    public async Task BoundHttp_LeavesByTheChosenAddress()
    {
        var local = IPAddress.Parse("127.0.0.2");
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var seen = AnswerAsync(server);
        using var http = new HttpClient(BoundHttp.Handler(local));

        Assert.Equal("ok", await http.GetStringAsync($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/"));
        Assert.Equal(local, await seen);

        static async Task<IPAddress> AnswerAsync(TcpListener l)
        {
            using var c = await l.AcceptTcpClientAsync();
            var s = c.GetStream();
            _ = await s.ReadAsync(new byte[4096]);
            await s.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"u8.ToArray());
            return ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
        }
    }

    [Fact]
    public async Task Ftp_LeavesByTheChosenAddress()
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        await using var ftp = new FluentFtpOps("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port, localIp: IPAddress.Parse("127.0.0.2"));
        var ask = ftp.SizeAsync("/x");
        using (var c = await server.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10)))
            Assert.Equal(IPAddress.Parse("127.0.0.2"), ((IPEndPoint)c.Client.RemoteEndPoint!).Address);
        server.Stop();
        await Assert.ThrowsAnyAsync<IOException>(() => ask);
    }
}
