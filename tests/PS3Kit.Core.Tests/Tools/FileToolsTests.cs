using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using PS3Kit.Core.Tools;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Tools;

public sealed class FileToolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-tools-" + Guid.NewGuid().ToString("N"));

    public FileToolsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private string File_(string name, byte[] bytes)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllBytes(p, bytes);
        return p;
    }

    /// <summary>A PARAM.SFO with text fields and one number, laid out as the console writes it.</summary>
    internal static byte[] Sfo(params (string Key, object Value)[] fields)
    {
        var keys = new MemoryStream();
        var data = new MemoryStream();
        var index = new MemoryStream();
        foreach (var (key, value) in fields)
        {
            var bytes = value is int n ? BitConverter.GetBytes(n) : [.. Encoding.UTF8.GetBytes((string)value), 0];
            var entry = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)keys.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), (ushort)(value is int ? 0x0404 : 0x0204));
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), (uint)bytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(8), (uint)bytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(12), (uint)data.Length);
            index.Write(entry);
            keys.Write([.. Encoding.ASCII.GetBytes(key), 0]);
            data.Write(bytes);
        }
        var header = new byte[20];
        header[1] = (byte)'P'; header[2] = (byte)'S'; header[3] = (byte)'F';
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 0x101);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)(20 + index.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)(20 + index.Length + keys.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)fields.Length);
        return [.. header, .. index.ToArray(), .. keys.ToArray(), .. data.ToArray()];
    }

    [Fact]
    public void Sfo_ReadsTextAndNumberFields_InOrder()
    {
        var fields = SfoFile.Parse(Sfo(("CATEGORY", "HG"), ("PARENTAL_LEVEL", 9), ("TITLE", "Jogo de Exemplo — Edição"), ("TITLE_ID", "BLUS12345")))!;
        Assert.Equal(["CATEGORY=HG", "PARENTAL_LEVEL=9", "TITLE=Jogo de Exemplo — Edição", "TITLE_ID=BLUS12345"], fields.Select(f => f.Key + "=" + f.Value));
    }

    [Fact]
    public void Sfo_BrokenOrForeignFiles_AreNull_NeverAnException()
    {
        var good = Sfo(("TITLE", "Jogo"));
        Assert.Null(SfoFile.Parse(good.AsSpan(0, 30)));                 // cut
        Assert.Null(SfoFile.Parse(new byte[64]));                        // not an SFO
        var lying = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(lying.AsSpan(16), 9999);   // says it has more fields than fit
        Assert.Null(SfoFile.Parse(lying));
        var far = (byte[])good.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(far.AsSpan(12), 0xFFFFFF00);   // data table beyond the file
        Assert.Null(SfoFile.Parse(far));
        for (var i = 0; i < good.Length; i++)
        {
            var noisy = (byte[])good.Clone();
            noisy[i] ^= 0xFF;
            _ = SfoFile.Parse(noisy);   // must not throw, whatever it answers
        }
    }

    [Fact]
    public void Card_KnowsEachKindByItsContent()
    {
        Assert.Equal(FileKind.Sfo, FileCards.Describe(File_("PARAM.SFO", Sfo(("TITLE", "Jogo")))).Kind);
        Assert.Equal(FileKind.Theme, FileCards.Describe(File_("tema.p3t", [.. "P3TF"u8, .. new byte[100]])).Kind);

        var disc = new byte[40_000];
        Encoding.ASCII.GetBytes("PlayStation3").CopyTo(disc, 0x800);
        Assert.Equal(FileKind.Ps3Disc, FileCards.Describe(File_("jogo.iso", disc)).Kind);

        var unknown = FileCards.Describe(File_("notas.txt", "olá"u8.ToArray()));
        Assert.Equal((FileKind.Unknown, FileProblem.None, 4L), (unknown.Kind, unknown.Problem, unknown.Size));
    }

    [Fact]
    public void Card_ExtensionThatDoesNotMatchTheContent_IsPointedOut()
    {
        Assert.Equal(FileProblem.ExtensionDoesNotMatch, FileCards.Describe(File_("falso.pkg", new byte[500])).Problem);
        Assert.Equal(FileProblem.ExtensionDoesNotMatch, FileCards.Describe(File_("tema.zip", [.. "P3TF"u8, .. new byte[100]])).Problem);
        Assert.Equal(FileProblem.Truncated, FileCards.Describe(File_("cortado.sfo", Sfo(("TITLE", "Jogo")).AsSpan(0, 30).ToArray())).Problem);
    }

    [Fact]
    public void ConsoleSumTimeout_CoversTheMeasuredTimes_WithRoom()
    {
        // Medido no console: 1 GB em 43 s, 4,3 GB em 193 s.
        Assert.True(Md5Check.ConsoleSumTimeout(1L << 30) > TimeSpan.FromSeconds(43 * 2));
        Assert.True(Md5Check.ConsoleSumTimeout(4_613_734_400) > TimeSpan.FromSeconds(193 * 2));
    }

    [Fact]
    public void ConsoleMd5_ComesFromTheRealPage()
    {
        Assert.Equal("92fb4fa0b32461f1014f13653b600b40", Md5Check.ParseConsoleMd5(PS3Kit.Core.Tests.WebMan.PageParserTests.Fixture("md5-real-14750e.html")));
        Assert.Null(Md5Check.ParseConsoleMd5("<html>nada</html>"));
    }

    private sealed class Ps3 : IWebMan
    {
        public List<RemoteEntry>? Packages = [];
        public string Md5Page = "";
        public long? ExactSize = 400;
        public readonly List<string> Gets = [];
        public Task<WebManInfo?> ProbeAsync(CancellationToken ct) => Task.FromResult<WebManInfo?>(null);
        public Task<IReadOnlyList<RemoteEntry>> ListAsync(string dir, CancellationToken ct) =>
            Packages is null ? throw new WebManUnreachableException("404", statusCode: 404) : Task.FromResult<IReadOnlyList<RemoteEntry>>(Packages);
        public Task InstallAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(string toDir, Uri url, CancellationToken ct) => throw new NotSupportedException();
        public Task RefreshAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(string remotePath, CancellationToken ct) => throw new NotSupportedException();
        public Task<string> GetAsync(string pathAndQuery, CancellationToken ct)
        {
            if (pathAndQuery.StartsWith("/stat.ps3", StringComparison.Ordinal))
                return Task.FromResult(ExactSize is { } n ? $"Size: 1 KB ({n:N0} bytes)".Replace('.', ',') : "nada");
            Gets.Add(pathAndQuery);
            return Task.FromResult(Md5Page);
        }
    }

    /// <summary>The smallest file the program takes for a package.</summary>
    private string Pkg(string name = "Meu Pacote.pkg")
    {
        var bytes = new byte[400];
        bytes[0] = 0x7F; bytes[1] = (byte)'P'; bytes[2] = (byte)'K'; bytes[3] = (byte)'G';
        Encoding.ASCII.GetBytes("UP0001-BLUS12345_00-0000000000000000").CopyTo(bytes, 0x30);
        return File_(name, bytes);
    }

    [Fact]
    public async Task Compare_DiscImageOfUnknownConsole_IsLookedForInTheImageFolders()
    {
        var path = File_("Disco.iso", new byte[400]);
        var md5 = Convert.ToHexStringLower(MD5.HashData(File.ReadAllBytes(path)));
        var ps3 = new Ps3 { Packages = [new("Disco.iso", 1024, false)], Md5Page = "MD5: " + md5 };

        var r = await Md5Check.CompareAsync(ps3, path, null, default);

        Assert.Equal((CompareOutcome.Same, "/dev_hdd0/PS3ISO/Disco.iso"), (r.Outcome, r.RemotePath));
    }

    [Fact]
    public async Task Compare_SameSizeAndSum_IsTheSameFile_AndTheAddressIsEscaped()
    {
        var path = Pkg();
        var md5 = Convert.ToHexStringLower(MD5.HashData(File.ReadAllBytes(path)));
        // The listing rounds the size (here "1 KB"); the details page has the exact one.
        var ps3 = new Ps3 { Packages = [new("Meu Pacote.pkg", 1024, false)], Md5Page = "MD5: " + md5 };

        var r = await Md5Check.CompareAsync(ps3, path, null, default);

        Assert.Equal((CompareOutcome.Same, "/dev_hdd0/packages/Meu Pacote.pkg", md5), (r.Outcome, r.RemotePath, r.RemoteMd5));
        Assert.Equal(["/md5.ps3/dev_hdd0/packages/Meu%20Pacote.pkg"], ps3.Gets);
    }

    [Fact]
    public async Task Compare_TellsEachWayOfNotBeingTheSame()
    {
        var path = Pkg();
        async Task<CompareOutcome> With(Ps3 ps3) => (await Md5Check.CompareAsync(ps3, path, null, default)).Outcome;

        Assert.Equal(CompareOutcome.DifferentContent, await With(new Ps3 { Packages = [new("Meu Pacote.pkg", 400, false)], Md5Page = "MD5: " + new string('0', 32) }));
        Assert.Equal(CompareOutcome.NoAnswer, await With(new Ps3 { Packages = [new("Meu Pacote.pkg", 400, false)], Md5Page = "erro" }));
        Assert.Equal(CompareOutcome.NotOnConsole, await With(new Ps3 { Packages = [new("Outro.pkg", 400, false)] }));
        Assert.Equal(CompareOutcome.NotOnConsole, await With(new Ps3 { Packages = null }));

        var differentSize = new Ps3 { Packages = [new("Meu Pacote.pkg", 400, false)], ExactSize = 399 };
        Assert.Equal(CompareOutcome.DifferentSize, await With(differentSize));
        Assert.Empty(differentSize.Gets);   // the sum is not asked when the size already tells

        // No exact size from the console: the sum alone decides.
        var md5 = Convert.ToHexStringLower(MD5.HashData(File.ReadAllBytes(path)));
        Assert.Equal(CompareOutcome.Same, await With(new Ps3 { Packages = [new("Meu Pacote.pkg", 1, false)], ExactSize = null, Md5Page = "MD5: " + md5 }));

        Assert.Equal(CompareOutcome.NotSendable, (await Md5Check.CompareAsync(new Ps3(), File_("notas.txt", [1]), null, default)).Outcome);
    }
}
