using System.Text;
using PS3Kit.Core.Items;

namespace PS3Kit.Core.Tests.Items;

public sealed class PkgHeaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-" + Guid.NewGuid().ToString("N"));

    public PkgHeaderTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>Cabeçalho sintético de 256 bytes (sem conteúdo de jogo).</summary>
    internal static byte[] FakeHeader(string contentId)
    {
        var h = new byte[256];
        h[0] = 0x7F; h[1] = (byte)'P'; h[2] = (byte)'K'; h[3] = (byte)'G';
        Encoding.ASCII.GetBytes(contentId).CopyTo(h, 0x30);
        return h;
    }

    [Fact]
    public void PkgHeader_ReadsContentId()
    {
        var p = Path.Combine(_dir, "a.pkg");
        File.WriteAllBytes(p, FakeHeader("UP0000-TEST00001_00-PS3KITTESTPKG000"));
        var info = PkgHeader.Read(p);
        Assert.NotNull(info);
        Assert.Equal("UP0000-TEST00001_00-PS3KITTESTPKG000", info!.ContentId);
        Assert.Equal("TEST00001", info.TitleId);
        Assert.Null(info.Title);
    }

    /// <summary>Cabeçalho com tamanho declarado e a lista de metadados como nos pacotes reais (tipo de conteúdo no id 2).</summary>
    internal static byte[] FakeHeaderWithMeta(string contentId, int contentType, long declaredSize)
    {
        var h = new byte[512];
        FakeHeader(contentId).CopyTo(h, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x08), 0x100);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x0C), 3);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(h.AsSpan(0x18), (ulong)declaredSize);
        uint[] entries = [1, 3, 2, (uint)contentType, 3, 0x5E];
        for (var i = 0; i < 3; i++)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x100 + i * 12), entries[i * 2]);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x104 + i * 12), 4);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x108 + i * 12), entries[i * 2 + 1]);
        }
        return h;
    }

    [Theory]
    [InlineData(5, PkgFamily.GameOrApp)]
    [InlineData(4, PkgFamily.GameData)]
    [InlineData(9, PkgFamily.Theme)]
    [InlineData(0x12, PkgFamily.Ps2)]
    [InlineData(0x77, PkgFamily.Unknown)]
    public void PkgHeader_ReadsContentTypeAndDeclaredSize(int type, PkgFamily family)
    {
        var p = Path.Combine(_dir, $"t{type}.pkg");
        File.WriteAllBytes(p, FakeHeaderWithMeta("UP0000-TEST00001_00-PS3KITTESTPKG000", type, 512));

        var info = PkgHeader.Read(p)!;

        Assert.Equal(type, info.ContentType);
        Assert.Equal(family, info.Family);
        Assert.Equal(512, info.DeclaredSize);
        Assert.False(info.IsTruncated(512));
        Assert.True(info.IsTruncated(511));
    }

    [Fact]
    public void PkgHeader_NoMetadata_TypeAndSizeUnknown_NeverTruncated()
    {
        var p = Path.Combine(_dir, "plain.pkg");
        File.WriteAllBytes(p, FakeHeader("UP0000-TEST00001_00-PS3KITTESTPKG000"));

        var info = PkgHeader.Read(p)!;

        Assert.Null(info.ContentType);
        Assert.Null(info.DeclaredSize);
        Assert.False(info.IsTruncated(1));
    }

    [Fact]
    public void PkgHeader_MetadataPointingOutsideTheFile_IsIgnored()
    {
        var h = FakeHeaderWithMeta("UP0000-TEST00001_00-PS3KITTESTPKG000", 5, 512);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(h.AsSpan(0x08), 0x7FFFFFFF);
        var p = Path.Combine(_dir, "wild.pkg");
        File.WriteAllBytes(p, h);

        Assert.Null(PkgHeader.Read(p)!.ContentType);
    }

    [Fact]
    public void PkgHeader_BadMagicOrShortFile_ReturnsNull()
    {
        var bad = Path.Combine(_dir, "bad.pkg");
        File.WriteAllBytes(bad, new byte[256]);
        var shortF = Path.Combine(_dir, "short.pkg");
        File.WriteAllBytes(shortF, new byte[] { 0x7F, (byte)'P', (byte)'K', (byte)'G' });
        Assert.Null(PkgHeader.Read(bad));
        Assert.Null(PkgHeader.Read(shortF));
        Assert.Null(PkgHeader.Read(Path.Combine(_dir, "nao-existe.pkg")));
    }

    [Fact]
    public void PkgHeader_MalformedContentId_HasNullTitleId()
    {
        var p = Path.Combine(_dir, "m.pkg");
        File.WriteAllBytes(p, FakeHeader("CURTO"));
        var info = PkgHeader.Read(p);
        Assert.NotNull(info);
        Assert.Null(info!.TitleId);
    }
}
