using System.Text;
using PS3Kit.Core.Tools;

namespace PS3Kit.Core.Tests.Tools;

public sealed class IsoImageTests : IDisposable
{
    private const int S = 2048;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-iso-" + Guid.NewGuid().ToString("N"));

    public IsoImageTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private static byte[] Rec(string? name, int lba, int length, bool dir, bool unicode = false, bool more = false, byte special = 0)
    {
        var id = name is null ? [special] : unicode ? Encoding.BigEndianUnicode.GetBytes(name) : Encoding.ASCII.GetBytes(name);
        var len = 33 + id.Length;
        if (len % 2 == 1) len++;
        var r = new byte[len];
        r[0] = (byte)len;
        BitConverter.GetBytes((uint)lba).CopyTo(r, 2);
        BitConverter.GetBytes((uint)length).CopyTo(r, 10);
        r[25] = (byte)((dir ? 2 : 0) | (more ? 0x80 : 0));
        r[32] = (byte)id.Length;
        id.CopyTo(r, 33);
        return r;
    }

    private static void Put(byte[] image, int lba, params byte[][] records)
    {
        var pos = lba * S;
        foreach (var r in records) { r.CopyTo(image, pos); pos += r.Length; }
    }

    private static void Descriptor(byte[] image, int lba, byte type, int rootLba, bool joliet = false)
    {
        var at = lba * S;
        image[at] = type;
        Encoding.ASCII.GetBytes("CD001").CopyTo(image, at + 1);
        if (joliet) { image[at + 88] = 0x25; image[at + 89] = 0x2F; image[at + 90] = 0x45; }
        if (type != 255) Rec(null, rootLba, S, true).CopyTo(image, at + 156);
    }

    /// <summary>A tiny image: root with A.TXT, a folder DIR with B.BIN in two extents, and (optionally) Joliet names.</summary>
    private string Image(bool joliet = false, Action<byte[]>? spoil = null)
    {
        var image = new byte[30 * S];
        Descriptor(image, 16, 1, 20);
        if (joliet) Descriptor(image, 17, 2, 22, true);
        Descriptor(image, joliet ? 18 : 17, 255, 0);
        Put(image, 20, Rec(null, 20, S, true), Rec(null, 20, S, true, special: 1), Rec("A.TXT;1", 24, 5, false), Rec("DIR", 21, S, true));
        Put(image, 21, Rec(null, 21, S, true), Rec(null, 20, S, true, special: 1), Rec("B.BIN;1", 25, S, false, more: true), Rec("B.BIN;1", 26, 3, false));
        Put(image, 22, Rec(null, 22, S, true), Rec(null, 22, S, true, special: 1), Rec("Um nome longo.txt", 24, 5, false, true), Rec("Pasta", 23, S, true, true));
        Put(image, 23, Rec(null, 23, S, true), Rec(null, 22, S, true, special: 1), Rec("b.bin", 25, S, false, true, true), Rec("b.bin", 26, 3, false, true));
        Encoding.ASCII.GetBytes("hello").CopyTo(image, 24 * S);
        for (var i = 0; i < S; i++) image[25 * S + i] = 7;
        image[26 * S] = 1; image[26 * S + 1] = 2; image[26 * S + 2] = 3;
        spoil?.Invoke(image);
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".iso");
        File.WriteAllBytes(path, image);
        return path;
    }

    [Fact]
    public void Read_ListsFilesAndFolders_DroppingTheVersionSuffix_AndJoiningExtents()
    {
        var entries = IsoImage.Read(Image());
        Assert.Equal(["A.TXT", "DIR", "DIR/B.BIN"], entries.Select(e => e.Path));
        Assert.Equal(5, entries[0].Size);
        Assert.True(entries[1].IsDirectory);
        Assert.Equal(S + 3, entries[2].Size);
        Assert.Equal(2, entries[2].Extents.Count);
        Assert.Equal(S + 8, IsoImage.TotalBytes(entries));
    }

    [Fact]
    public void Read_PrefersTheLongNames_WhenTheImageHasThem()
    {
        var entries = IsoImage.Read(Image(joliet: true));
        Assert.Equal(["Um nome longo.txt", "Pasta", "Pasta/b.bin"], entries.Select(e => e.Path));
    }

    [Fact]
    public async Task Extract_WritesTheSameBytes_AndRefusesAFolderThatIsNotEmpty()
    {
        var iso = Image();
        var entries = IsoImage.Read(iso);
        var dest = Path.Combine(_dir, "saida");
        var seen = new List<double>();

        await IsoImage.ExtractAsync(iso, entries, dest, new Sink(seen), CancellationToken.None);

        Assert.Equal("hello", File.ReadAllText(Path.Combine(dest, "A.TXT")));
        var b = File.ReadAllBytes(Path.Combine(dest, "DIR", "B.BIN"));
        Assert.Equal(S + 3, b.Length);
        Assert.Equal([7, 1, 2, 3], b[^4..]);
        Assert.Equal(1, seen[^1]);
        await Assert.ThrowsAsync<IOException>(() => IsoImage.ExtractAsync(iso, entries, dest, null, CancellationToken.None));
    }

    private sealed class Sink(List<double> into) : IProgress<double>
    {
        public void Report(double value) => into.Add(value);
    }

    [Fact]
    public void Read_NotAnImage_CutImage_AndFolderLoop_AreRefused()
    {
        var notIso = Path.Combine(_dir, "x.iso");
        File.WriteAllBytes(notIso, new byte[40 * S]);
        Assert.Throws<IsoFormatException>(() => IsoImage.Read(notIso));
        File.WriteAllBytes(notIso, new byte[100]);
        Assert.Throws<IsoFormatException>(() => IsoImage.Read(notIso));

        // A file that says it goes past the end of the image.
        Assert.Throws<IsoFormatException>(() => IsoImage.Read(Image(spoil: i => Put(i, 20, Rec(null, 20, S, true), Rec(null, 20, S, true, special: 1), Rec("A.TXT;1", 29, 5 * S, false)))));
        // A folder that lists itself.
        Assert.Throws<IsoFormatException>(() => IsoImage.Read(Image(spoil: i => Put(i, 21, Rec(null, 21, S, true), Rec(null, 20, S, true, special: 1), Rec("DE_NOVO", 21, S, true)))));
    }

    [Fact]
    public async Task NamesFromTheImage_NeverLeaveTheDestinationFolder()
    {
        var iso = Image(spoil: i => Put(i, 20, Rec(null, 20, S, true), Rec(null, 20, S, true, special: 1), Rec("..\\..\\fora.txt", 24, 5, false), Rec("CON", 24, 5, false)));
        var entries = IsoImage.Read(iso);
        Assert.Equal([".._.._fora.txt", "_CON"], entries.Select(e => e.Path));
        var dest = Path.Combine(_dir, "seguro");
        await IsoImage.ExtractAsync(iso, entries, dest, null, CancellationToken.None);
        Assert.Equal(2, Directory.GetFiles(dest).Length);
        Assert.False(File.Exists(Path.Combine(_dir, "fora.txt")));
    }
}
