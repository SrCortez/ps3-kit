using System.Text;

namespace PS3Kit.Core.Items;

/// <summary>Dados lidos do cabeçalho de um PKG. <see cref="Title"/> fica nulo: o PARAM.SFO está cifrado nos PKGs retail.</summary>
/// <param name="ContentType">Tipo de conteúdo dos metadados (4 = dados de jogo, 5 = jogo ou programa, 9 = tema…); nulo se ausente.</param>
/// <param name="DeclaredSize">Tamanho total que o cabeçalho declara; nulo se zero ou ilegível.</param>
public sealed record PkgInfo(string ContentId, string? Title, int? ContentType = null, long? DeclaredSize = null)
{
    public PkgFamily Family => ContentType switch
    {
        5 => PkgFamily.GameOrApp,
        4 => PkgFamily.GameData,
        9 => PkgFamily.Theme,
        6 => PkgFamily.Ps1,
        7 or 0xE or 0xF or 0x14 => PkgFamily.Psp,
        0x12 => PkgFamily.Ps2,
        0xB => PkgFamily.License,
        _ => PkgFamily.Unknown,
    };

    /// <summary>O arquivo é menor do que o cabeçalho diz: cópia ou download cortado.</summary>
    public bool IsTruncated(long fileSize) => DeclaredSize is { } d && fileSize < d;

    /// <summary>Id do jogo (ex. BLUS12345) = ContentId[7..16); nulo se o ContentId for malformado.</summary>
    public string? TitleId =>
        ContentId.Length >= 16 && ContentId[6] == '-' ? ContentId.Substring(7, 9) : null;
}

/// <summary>O que o cabeçalho garante sobre o tipo. "Dados de jogo" cobre atualização, conteúdo extra e programa caseiro: não dá para separar.</summary>
public enum PkgFamily { Unknown, GameOrApp, GameData, Theme, Ps1, Ps2, Psp, License }

public static class PkgHeader
{
    private const int HeaderSize = 256;
    private const int MaxMetadataBytes = 4096;
    private const int ContentIdOffset = 0x30;
    private const int ContentIdLength = 36;

    /// <summary>Lê o cabeçalho; devolve null se o arquivo não existe, é curto ou não tem a assinatura 7F 'PKG'.</summary>
    public static PkgInfo? Read(string path)
    {
        try
        {
            var buf = new byte[HeaderSize];
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (fs.ReadAtLeast(buf, HeaderSize, throwOnEndOfStream: false) < HeaderSize) return null;
            if (buf[0] != 0x7F || buf[1] != (byte)'P' || buf[2] != (byte)'K' || buf[3] != (byte)'G') return null;

            var id = Encoding.ASCII.GetString(buf, ContentIdOffset, ContentIdLength).TrimEnd('\0', ' ');
            if (id.Length == 0) return null;

            var declared = (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(0x18));
            return new PkgInfo(id, null, ContentType(fs, buf), declared > 0 ? declared : null);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Procura o metadado 2 (tipo de conteúdo). Cada entrada: id (4 bytes), tamanho (4 bytes), dados; tudo big-endian.</summary>
    private static int? ContentType(FileStream fs, byte[] header)
    {
        var offset = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x08));
        var count = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0x0C));
        if (offset < HeaderSize / 2 || offset >= fs.Length || count is 0 or > 64) return null;

        var meta = new byte[(int)Math.Min(MaxMetadataBytes, fs.Length - offset)];
        fs.Position = offset;
        var read = fs.ReadAtLeast(meta, meta.Length, throwOnEndOfStream: false);
        var at = 0;
        for (var i = 0; i < count && at + 8 <= read; i++)
        {
            var id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(meta.AsSpan(at));
            var size = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(meta.AsSpan(at + 4));
            if (size > MaxMetadataBytes) return null;
            if (id == 2 && size >= 4 && at + 12 <= read)
                return (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(meta.AsSpan(at + 8));
            at += 8 + (int)size;
        }
        return null;
    }
}
