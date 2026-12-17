using System.Buffers.Binary;
using System.Text;
using PS3Kit.Core.Tools;

namespace PS3Kit.Core.Tests.Tools;

public sealed class Ps3IsoBuilderTests : IDisposable
{
    private const int S = 2048;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-mkiso-" + Guid.NewGuid().ToString("N"));
    private string Game => Path.Combine(_dir, "jogo");

    public Ps3IsoBuilderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private void Put(string relative, byte[] content)
    {
        var path = Path.Combine(Game, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    private static byte[] Bytes(int length, int seed)
    {
        var b = new byte[length];
        new Random(seed).NextBytes(b);
        return b;
    }

    private void SampleGame()
    {
        Put("PS3_DISC.SFB", Bytes(1536, 1));
        Put(@"PS3_GAME\PARAM.SFO", FileToolsTests.Sfo(("TITLE", "Jogo de Exemplo: Edição"), ("TITLE_ID", "BLUS12345")));
        Put(@"PS3_GAME\USRDIR\EBOOT.BIN", Bytes(5000, 2));
        Put(@"PS3_GAME\USRDIR\dados\som.pak", Bytes(10_000, 3));
        Put(@"PS3_GAME\USRDIR\dados\vazio.txt", []);
        Put(@"PS3_UPDATE\PS3UPDAT.PUP", Bytes(3000, 4));
    }

    [Fact]
    public async Task ARoundTrip_EveryFileComesBackEqual_AndTheSystemUpdateStaysOut()
    {
        SampleGame();
        var layout = Ps3IsoBuilder.Plan(Game);
        Assert.Equal("BLUS12345", layout.TitleId);
        Assert.Equal("Jogo de Exemplo Edição [BLUS12345].iso", layout.SuggestedFileName);
        Assert.Equal(1, layout.SkippedUpdateFiles);
        Assert.Equal(5, layout.FileCount);

        var iso = Path.Combine(_dir, "saida.iso");
        await Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None);
        Assert.Equal(layout.IsoBytes, new FileInfo(iso).Length);
        Assert.False(File.Exists(iso + ".part"));

        var entries = IsoImage.Read(iso);
        Assert.Contains(entries, e => e.Path == "PS3_UPDATE" && e.IsDirectory);
        Assert.DoesNotContain(entries, e => e.Path.Contains("PUP"));
        Assert.Contains(entries, e => e.Path == "PS3_GAME/USRDIR/dados/som.pak");   // lower case kept in the long-name tree

        var back = Path.Combine(_dir, "volta");
        await IsoImage.ExtractAsync(iso, entries, back, null, CancellationToken.None);
        foreach (var rel in new[] { "PS3_DISC.SFB", @"PS3_GAME\PARAM.SFO", @"PS3_GAME\USRDIR\EBOOT.BIN", @"PS3_GAME\USRDIR\dados\som.pak", @"PS3_GAME\USRDIR\dados\vazio.txt" })
            Assert.Equal(File.ReadAllBytes(Path.Combine(Game, rel)), File.ReadAllBytes(Path.Combine(back, rel)));
    }

    [Fact]
    public async Task TheFirstSectors_SayItIsAPs3Disc_WithTheGameId()
    {
        SampleGame();
        var layout = Ps3IsoBuilder.Plan(Game);
        var iso = Path.Combine(_dir, "saida.iso");
        await Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None);
        var b = File.ReadAllBytes(iso);
        var sectors = (uint)(b.Length / S);

        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(b));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(8)));
        Assert.Equal(sectors - 1, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(12)));
        Assert.Equal("PlayStation3\0\0\0\0", Encoding.ASCII.GetString(b, S, 16));
        Assert.Equal("BLUS-12345".PadRight(32), Encoding.ASCII.GetString(b, S + 16, 32));

        Assert.Equal("\u0001CD001\u0001", Encoding.ASCII.GetString(b, 16 * S, 7));
        Assert.Equal("PS3VOLUME".PadRight(32), Encoding.ASCII.GetString(b, 16 * S + 40, 32));
        Assert.Equal(sectors, BitConverter.ToUInt32(b, 16 * S + 80));
        Assert.Equal(sectors, BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16 * S + 84)));
        Assert.Equal(2, b[17 * S]);
        Assert.Equal(255, b[18 * S]);
        Assert.Equal(20u, BitConverter.ToUInt32(b, 16 * S + 140));

        // The main tree has the names in capitals: the first path table lists PS3_GAME, PS3_UPDATE, USRDIR, DADOS.
        var table = Encoding.ASCII.GetString(b, 20 * S, (int)BitConverter.ToUInt32(b, 16 * S + 132));
        Assert.Contains("PS3_GAME", table);
        Assert.Contains("DADOS", table);
        Assert.DoesNotContain("dados", table);
    }

    [Fact]
    public async Task AFileLargerThanOneExtent_IsWrittenInPieces_AndReadsBackWhole()
    {
        SampleGame();
        Put(@"PS3_GAME\USRDIR\grande.bin", Bytes(3 * 4096 + 100, 5));
        var layout = Ps3IsoBuilder.Plan(Game, maxExtent: 4096);
        var iso = Path.Combine(_dir, "saida.iso");
        await Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None);

        var big = IsoImage.Read(iso).Single(e => e.Path.EndsWith("grande.bin"));
        Assert.Equal(4, big.Extents.Count);
        Assert.Equal(3 * 4096 + 100, big.Size);
        var back = Path.Combine(_dir, "volta");
        await IsoImage.ExtractAsync(iso, IsoImage.Read(iso), back, null, CancellationToken.None);
        Assert.Equal(File.ReadAllBytes(Path.Combine(Game, @"PS3_GAME\USRDIR\grande.bin")), File.ReadAllBytes(Path.Combine(back, @"PS3_GAME\USRDIR\grande.bin")));
    }

    [Fact]
    public async Task AFileThatCameSplitIn666Parts_BecomesOneFileAgain()
    {
        SampleGame();
        Put(@"PS3_GAME\USRDIR\filme.dat.66600", Bytes(3000, 6));
        Put(@"PS3_GAME\USRDIR\filme.dat.66601", Bytes(1234, 7));
        var layout = Ps3IsoBuilder.Plan(Game);
        var iso = Path.Combine(_dir, "saida.iso");
        await Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None);

        var entries = IsoImage.Read(iso);
        Assert.Equal(4234, entries.Single(e => e.Path.EndsWith("filme.dat")).Size);
        Assert.DoesNotContain(entries, e => e.Path.Contains(".666"));
    }

    [Theory]
    [InlineData("filme.dat.66601")]   // without the .66600
    [InlineData("filme.dat.66600", "filme.dat.66602")]   // a hole in the middle
    public void ASplitFileWithAPieceMissing_IsRefused_AndNamed(params string[] pieces)
    {
        SampleGame();
        foreach (var p in pieces) Put(@"PS3_GAME\USRDIR\" + p, Bytes(10, 6));
        var e = Assert.Throws<IsoBuildException>(() => Ps3IsoBuilder.Plan(Game));
        Assert.Equal(IsoBuildProblem.MissingPart, e.Problem);
        Assert.Contains(pieces[^1], e.Message);
    }

    [Fact]
    public void AShortcutInsideTheFolder_IsRefused_InsteadOfLeftOutInSilence()
    {
        SampleGame();
        var elsewhere = Directory.CreateDirectory(Path.Combine(_dir, "fora")).FullName;
        var link = Path.Combine(Game, "PS3_GAME", "LINK");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{elsewhere}\"") { CreateNoWindow = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(link));
        var e = Assert.Throws<IsoBuildException>(() => Ps3IsoBuilder.Plan(Game));
        Directory.Delete(link);
        Assert.Equal(IsoBuildProblem.Link, e.Problem);
        Assert.Contains("LINK", e.Message);
    }

    [Fact]
    public async Task AFolderWithManyFiles_SpillsIntoMoreSectors_AndNothingIsLost()
    {
        SampleGame();
        for (var i = 0; i < 300; i++) Put($@"PS3_GAME\USRDIR\muitos\arquivo-com-nome-comprido-{i:000}.dat", Bytes(10 + i, i));
        var layout = Ps3IsoBuilder.Plan(Game);
        var iso = Path.Combine(_dir, "saida.iso");
        await Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None);
        var entries = IsoImage.Read(iso);
        Assert.Equal(300, entries.Count(e => e.Path.StartsWith("PS3_GAME/USRDIR/muitos/")));
        Assert.Equal(10 + 299, entries.Single(e => e.Path.EndsWith("-299.dat")).Size);
    }

    [Fact]
    public void AFolderThatIsNotAGame_IsRefused()
    {
        Put("qualquer.txt", [1]);
        Assert.Equal(IsoBuildProblem.NotAGameFolder, Assert.Throws<IsoBuildException>(() => Ps3IsoBuilder.Plan(Game)).Problem);
        Put(@"PS3_GAME\PARAM.SFO", FileToolsTests.Sfo(("TITLE", "Sem número")));
        Assert.Equal(IsoBuildProblem.NotAGameFolder, Assert.Throws<IsoBuildException>(() => Ps3IsoBuilder.Plan(Game)).Problem);
    }

    [Fact]
    public async Task NothingIsWrittenOverAnExistingFile_AndACancelLeavesNoPartBehind()
    {
        SampleGame();
        var layout = Ps3IsoBuilder.Plan(Game);
        var iso = Path.Combine(_dir, "saida.iso");
        File.WriteAllText(iso, "meu");
        await Assert.ThrowsAsync<IOException>(() => Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None));
        Assert.Equal("meu", File.ReadAllText(iso));

        var other = Path.Combine(_dir, "outra.iso");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ps3IsoBuilder.WriteAsync(layout, other, null, stop.Token));
        Assert.False(File.Exists(other));
        Assert.False(File.Exists(other + ".part"));
    }

    [Fact]
    public async Task AFileThatChangedAfterThePlan_StopsTheWriting()
    {
        SampleGame();
        var layout = Ps3IsoBuilder.Plan(Game);
        Put(@"PS3_GAME\USRDIR\EBOOT.BIN", Bytes(9000, 9));
        var iso = Path.Combine(_dir, "saida.iso");
        var e = await Assert.ThrowsAsync<IsoBuildException>(() => Ps3IsoBuilder.WriteAsync(layout, iso, null, CancellationToken.None));
        Assert.Equal(IsoBuildProblem.SourceChanged, e.Problem);
        Assert.False(File.Exists(iso + ".part"));
    }
}
