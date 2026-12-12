using System.Buffers.Binary;
using System.Text;
using PS3Kit.Core.Items;

namespace PS3Kit.Core.Tests.Items;

public sealed class IsoSnifferTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-sniff-" + Guid.NewGuid().ToString("N"));
    public IsoSnifferTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>Imagem mínima: só os setores de identificação, sem conteúdo de jogo.</summary>
    internal static byte[] Image(string? system, string? cnf, int sectorSize = 2048, int dataOffset = 0, bool ps3 = false)
    {
        var img = new byte[20 * sectorSize];
        void Put(int lba, int at, byte[] data) => data.CopyTo(img, lba * sectorSize + dataOffset + at);
        if (ps3) Encoding.ASCII.GetBytes("PlayStation3").CopyTo(img, 0x800);
        if (system is null) return img;

        Put(16, 0, [1]);
        Put(16, 1, Encoding.ASCII.GetBytes("CD001"));
        Put(16, 8, Encoding.ASCII.GetBytes(system.PadRight(32)));
        var root = new byte[34];
        root[0] = 34;
        BinaryPrimitives.WriteUInt32LittleEndian(root.AsSpan(2), 18);
        BinaryPrimitives.WriteUInt32LittleEndian(root.AsSpan(10), 2048);
        Put(16, 156, root);

        if (cnf is null) return img;
        var name = Encoding.ASCII.GetBytes("SYSTEM.CNF;1");
        var entry = new byte[33 + name.Length + 1];
        entry[0] = (byte)entry.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(2), 19);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(10), (uint)cnf.Length);
        entry[32] = (byte)name.Length;
        name.CopyTo(entry, 33);
        // Antes dele, os dois registros de sempre ("." e "..").
        var dot = new byte[34]; dot[0] = 34; dot[32] = 1;
        Put(18, 0, dot);
        Put(18, 34, dot);
        Put(18, 68, entry);
        Put(19, 0, Encoding.ASCII.GetBytes(cnf));
        return img;
    }

    private string File_(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    [Fact]
    public void Ps3_ByTheTextInSectorOne() =>
        Assert.Equal(DiscSystem.Ps3, IsoSniffer.Detect(File_("a.iso", Image(null, null, ps3: true))));

    [Fact]
    public void Psp_BySystemId() =>
        Assert.Equal(DiscSystem.Psp, IsoSniffer.Detect(File_("a.iso", Image("PSP GAME", null))));

    [Fact]
    public void Ps2_BySystemCnfBoot2() =>
        Assert.Equal(DiscSystem.Ps2, IsoSniffer.Detect(File_("a.iso", Image("PLAYSTATION", "BOOT2 = cdrom0:\\XXXX_000.00;1\r\n"))));

    [Fact]
    public void Ps1_BySystemCnfBoot() =>
        Assert.Equal(DiscSystem.Ps1, IsoSniffer.Detect(File_("a.iso", Image("PLAYSTATION", "BOOT = cdrom:\\XXXX_000.00;1\r\n"))));

    [Fact]
    public void Ps1_RawSectors_AsInBinFiles() =>
        Assert.Equal(DiscSystem.Ps1, IsoSniffer.Detect(File_("a.bin", Image("PLAYSTATION", "BOOT = cdrom:\\XXXX_000.00;1\r\n", 2352, 24))));

    [Fact]
    public void PlayStationWithoutSystemCnf_IsNotGuessed() =>
        Assert.Equal(DiscSystem.Unknown, IsoSniffer.Detect(File_("a.iso", Image("PLAYSTATION", null))));

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(40960)]
    public void EmptyShortOrBlank_IsUnknown(int size) =>
        Assert.Equal(DiscSystem.Unknown, IsoSniffer.Detect(File_("a.iso", new byte[size])));

    [Fact]
    public void OtherDisc_IsUnknown() =>
        Assert.Equal(DiscSystem.Unknown, IsoSniffer.Detect(File_("a.iso", Image("OUTRO SISTEMA", null))));

    [Fact]
    public void BrokenDirectory_IsUnknown_NoThrow()
    {
        var img = Image("PLAYSTATION", "BOOT2");
        img[18 * 2048 + 68] = 5;   // registro com tamanho impossível
        Assert.Equal(DiscSystem.Unknown, IsoSniffer.Detect(File_("a.iso", img)));
    }

    [Fact]
    public void MissingFile_IsUnknown() => Assert.Equal(DiscSystem.Unknown, IsoSniffer.Detect(Path.Combine(_dir, "nao-existe.iso")));
}
