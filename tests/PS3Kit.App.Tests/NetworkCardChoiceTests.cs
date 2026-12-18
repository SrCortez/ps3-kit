using System.Net;
using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Connect;
using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;

namespace PS3Kit.App.Tests;

public sealed class NetworkCardChoiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ps3kit-placa").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Net : IPs3Network
    {
        private readonly FakeNetwork _inner = new();
        public List<NetworkCard> On = [];
        public IReadOnlyList<NetworkCard> Cards() => On.ToList();
        public IClock Clock => _inner.Clock;
        public Task<IReadOnlyList<FoundPs3>> ScanAsync(CancellationToken ct) => _inner.ScanAsync(ct);
        public Task<ConnectResult> ConnectAsync(string ip, CancellationToken ct) => _inner.ConnectAsync(ip, ct);
        public SenderLease CreateSender(Ps3Session s, bool pulls, SentRegistry r) => _inner.CreateSender(s, pulls, r);
    }

    private static NetworkCard Card(string id, string ip, bool isVirtual = false) => new(id, id, [(IPAddress.Parse(ip), 24)], IsVirtual: isVirtual);

    private AppConfig Config() => new(Path.Combine(_dir, "config.json"));

    [Fact]
    public void OneCard_NothingToChoose()
    {
        var vm = new ConnectViewModel(new Net { On = [Card("a", "192.168.1.20")] }, Config(), new FakeDialogs());
        Assert.False(vm.HasCardChoice);
        Assert.Null(vm.DirectCableText);
    }

    [Fact]
    public void ChoiceIsKept_SurvivesTheCardGoingOff_AndComesBack()
    {
        var net = new Net { On = [Card("a", "192.168.1.20"), Card("vpn", "10.8.0.2", true)] };
        var config = Config();
        var vm = new ConnectViewModel(net, config, new FakeDialogs());
        Assert.True(vm.HasCardChoice);
        Assert.Null(vm.SelectedCard!.Id);

        vm.SelectedCard = vm.Cards.Single(c => c.Id == "a");
        Assert.Equal("a", config.NetworkCard);

        net.On.RemoveAt(0);
        vm.RefreshCards();
        Assert.Null(vm.SelectedCard!.Id);
        Assert.NotNull(vm.CardNote);
        Assert.Equal("a", config.NetworkCard);   // só a pessoa troca a escolha

        net.On.Insert(0, Card("a", "192.168.1.20"));
        vm.RefreshCards();
        Assert.Equal("a", vm.SelectedCard!.Id);
        Assert.Null(vm.CardNote);

        vm.SelectedCard = vm.Cards[0];
        Assert.Null(config.NetworkCard);
    }

    [Fact]
    public void DirectCable_ShowsWhatToTypeOnThePs3()
    {
        var vm = new ConnectViewModel(new Net { On = [Card("Ethernet", "169.254.7.8")] }, Config(), new FakeDialogs());
        Assert.Contains("169.254.7.9", vm.DirectCableText);
        Assert.Contains("255.255.0.0", vm.DirectCableText);
    }
}
