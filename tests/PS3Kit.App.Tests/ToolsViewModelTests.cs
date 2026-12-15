using System.Security.Cryptography;
using System.Text;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

public sealed class ToolsViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-toolsvm-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeNetwork _net = new();

    public ToolsViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    /// <summary>The smallest disc image: a root folder with one file, "A.TXT" = "hello".</summary>
    private string Iso(string name = "Disco.iso")
    {
        const int S = 2048;
        var image = new byte[24 * S];
        static byte[] Rec(byte[] id, int lba, int length, bool dir)
        {
            var r = new byte[34 + id.Length - (id.Length % 2 == 1 ? 1 : 0)];
            r[0] = (byte)r.Length;
            BitConverter.GetBytes((uint)lba).CopyTo(r, 2);
            BitConverter.GetBytes((uint)length).CopyTo(r, 10);
            r[25] = (byte)(dir ? 2 : 0);
            r[32] = (byte)id.Length;
            id.CopyTo(r, 33);
            return r;
        }
        image[16 * S] = 1;
        Encoding.ASCII.GetBytes("CD001").CopyTo(image, 16 * S + 1);
        Rec([0], 20, S, true).CopyTo(image, 16 * S + 156);
        image[17 * S] = 255;
        Encoding.ASCII.GetBytes("CD001").CopyTo(image, 17 * S + 1);
        var pos = 20 * S;
        foreach (var r in new[] { Rec([0], 20, S, true), Rec([1], 20, S, true), Rec(Encoding.ASCII.GetBytes("A.TXT;1"), 22, 5, false) }) { r.CopyTo(image, pos); pos += r.Length; }
        Encoding.ASCII.GetBytes("hello").CopyTo(image, 22 * S);
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, image);
        return p;
    }

    [Fact]
    public async Task Build_MakesTheIsoWithTheGamesNameAndNumber_AndNeverOverWhatIsThere()
    {
        var game = Path.Combine(_dir, "jogo");
        Directory.CreateDirectory(Path.Combine(game, "PS3_GAME", "USRDIR"));
        // The smallest PARAM.SFO with TITLE and TITLE_ID.
        byte[] Sfo()
        {
            var keys = Encoding.ASCII.GetBytes("TITLE\0TITLE_ID\0\0");
            var data = Encoding.ASCII.GetBytes("Jogo\0\0\0\0BLES00001\0\0\0");
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write([0, (byte)'P', (byte)'S', (byte)'F']); w.Write(0x101); w.Write(20 + 32); w.Write(20 + 32 + keys.Length); w.Write(2);
            w.Write((ushort)0); w.Write((ushort)0x0204); w.Write(5); w.Write(8); w.Write(0);
            w.Write((ushort)6); w.Write((ushort)0x0204); w.Write(10); w.Write(12); w.Write(8);
            w.Write(keys); w.Write(data);
            return m.ToArray();
        }
        File.WriteAllBytes(Path.Combine(game, "PS3_GAME", "PARAM.SFO"), Sfo());
        File.WriteAllText(Path.Combine(game, "PS3_GAME", "USRDIR", "EBOOT.BIN"), "programa");
        var vm = new ToolsViewModel(_dialogs);
        _dialogs.PickedFolder = game;   // the fake answers both questions with the same folder

        await vm.BuildCommand.ExecuteAsync(null);

        var iso = Path.Combine(game, "Jogo [BLES00001].iso");
        Assert.True(File.Exists(iso), vm.BuildText);
        Assert.Contains(iso, vm.BuildText);
        Assert.Contains(PS3Kit.Core.Tools.IsoImage.Read(iso), e => e.Path == "PS3_GAME/USRDIR/EBOOT.BIN" && e.Size == 8);

        var before = File.GetLastWriteTimeUtc(iso);
        await vm.BuildCommand.ExecuteAsync(null);
        Assert.Contains("Já existe", vm.BuildText);
        Assert.Equal(before, File.GetLastWriteTimeUtc(iso));

        _dialogs.PickedFolder = _dir;   // not a game folder
        await vm.BuildCommand.ExecuteAsync(null);
        Assert.Contains("PS3_GAME", vm.BuildText);
        Assert.False(vm.IsBuilding);
    }

    [Fact]
    public async Task Extract_PutsTheContentInANewFolderNamedAfterTheImage_AndNeverOverWhatIsThere()
    {
        var vm = new ToolsViewModel(_dialogs);
        _dialogs.Picked = [Iso()];
        _dialogs.PickedFolder = _dir;

        await vm.ExtractCommand.ExecuteAsync(null);

        Assert.Equal("hello", File.ReadAllText(Path.Combine(_dir, "Disco", "A.TXT")));
        Assert.Contains("Disco.iso", vm.ExtractText);
        Assert.False(vm.IsExtracting);

        await vm.ExtractCommand.ExecuteAsync(null);   // the folder is there now
        Assert.Contains("Já existe", vm.ExtractText);
    }

    [Fact]
    public async Task Extract_APieceOfASplitImage_IsRefusedBeforeAskingForTheDestination()
    {
        var vm = new ToolsViewModel(_dialogs);
        var piece = Path.Combine(_dir, "Disco.iso.0");
        File.WriteAllBytes(piece, new byte[10]);
        _dialogs.Picked = [piece];
        _dialogs.PickedFolder = null;   // had it asked, the command would have left without a word

        await vm.ExtractCommand.ExecuteAsync(null);

        Assert.Contains("imagem dividida", vm.ExtractText);
    }

    [Fact]
    public async Task Extract_AFileThatIsNotAnImage_SaysSo_AndWritesNothing()
    {
        var vm = new ToolsViewModel(_dialogs);
        _dialogs.Picked = [Pkg()];
        _dialogs.PickedFolder = _dir;

        await vm.ExtractCommand.ExecuteAsync(null);

        Assert.Contains("não é uma imagem de disco", vm.ExtractText);
        Assert.False(Directory.Exists(Path.Combine(_dir, "Pacote")));
    }

    private string Pkg(int length = 400, long declared = 400)
    {
        var bytes = new byte[length];
        bytes[0] = 0x7F; bytes[1] = (byte)'P'; bytes[2] = (byte)'K'; bytes[3] = (byte)'G';
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(0x18), declared);
        Encoding.ASCII.GetBytes("UP0001-BLUS12345_00-0000000000000000").CopyTo(bytes, 0x30);
        var p = Path.Combine(_dir, "Pacote.pkg");
        File.WriteAllBytes(p, bytes);
        return p;
    }

    [Fact]
    public void Describe_APackage_SaysWhatItIs_InWordsAPersonReads()
    {
        _dialogs.Picked = [Pkg()];
        var vm = new ToolsViewModel(_dialogs);

        vm.DescribeCommand.Execute(null);

        Assert.Equal("Pacote.pkg", vm.CardTitle);
        Assert.Contains(vm.Card, l => l.StartsWith("Tipo: pacote de PS3"));
        Assert.Contains("Identificador do jogo: BLUS12345", vm.Card);
        Assert.Null(vm.CardProblem);
    }

    [Fact]
    public void Describe_ACutPackage_Warns()
    {
        _dialogs.Picked = [Pkg(declared: 5000)];
        var vm = new ToolsViewModel(_dialogs);
        vm.DescribeCommand.Execute(null);
        Assert.Equal(Strings.Tools_Truncated, vm.CardProblem);
    }

    [Fact]
    public void Describe_SomethingElse_SaysItDoesNotKnow_AndNothingIsPickedMeansNothingHappens()
    {
        var vm = new ToolsViewModel(_dialogs);
        vm.DescribeCommand.Execute(null);
        Assert.Null(vm.CardTitle);

        var txt = Path.Combine(_dir, "notas.txt");
        File.WriteAllText(txt, "nada");
        _dialogs.Picked = [txt];
        vm.DescribeCommand.Execute(null);
        Assert.Contains(vm.Card, l => l.Contains("não reconheci"));
    }

    [Fact]
    public async Task Compare_SaysSame_OrCorrupted_OrMissing()
    {
        var path = Pkg();
        var md5 = Convert.ToHexStringLower(MD5.HashData(File.ReadAllBytes(path)));
        _dialogs.Picked = [path];
        var vm = new ToolsViewModel(_dialogs);
        vm.Attach(_net.Session);

        _net.Web.Dirs = new() { ["/dev_hdd0/packages"] = [new RemoteEntry("Pacote.pkg", 400, false)] };
        _net.Web.Page = _ => "MD5: " + md5;
        await vm.CompareCommand.ExecuteAsync(null);
        Assert.StartsWith("Igual.", vm.CompareText);

        _net.Web.Page = _ => "MD5: " + new string('0', 32);
        await vm.CompareCommand.ExecuteAsync(null);
        Assert.Contains("corrompida", vm.CompareText);

        _net.Web.Dirs = new() { ["/dev_hdd0/packages"] = [] };
        await vm.CompareCommand.ExecuteAsync(null);
        Assert.Contains("Não achei", vm.CompareText);

        _net.Web.Silent = true;
        await vm.CompareCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Tools_NoAnswer, vm.CompareText);
        Assert.False(vm.IsComparing);
    }
}
