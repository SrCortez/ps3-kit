using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PS3Kit.Core.Tools;

/// <summary>Leitor do <c>PARAM.SFO</c> (a ficha de um jogo, save ou pacote). Só lê; nunca escreve.</summary>
public static class SfoFile
{
    private const int MaxBytes = 1 << 20;
    private const int MaxEntries = 256;

    public static bool LooksLikeSfo(ReadOnlySpan<byte> head) =>
        head.Length >= 4 && head[0] == 0 && head[1] == (byte)'P' && head[2] == (byte)'S' && head[3] == (byte)'F';

    /// <summary>Os campos, na ordem do arquivo; null se não é um PARAM.SFO bem formado.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>>? Read(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is < 20 or > MaxBytes) return null;
            return Parse(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static IReadOnlyList<KeyValuePair<string, string>>? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 20 || !LooksLikeSfo(data)) return null;
        var keys = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        var values = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        if (count > MaxEntries || keys > data.Length || values > data.Length || 20 + count * 16 > data.Length) return null;

        var fields = new List<KeyValuePair<string, string>>();
        for (var i = 0; i < count; i++)
        {
            var entry = data.Slice(20 + i * 16, 16);
            var keyOffset = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var format = BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            var keyStart = keys + keyOffset;
            var valueStart = values + dataOffset;
            if (keyStart >= data.Length || valueStart > data.Length || length > data.Length - valueStart) return null;

            var keyBytes = data[(int)keyStart..];
            var end = keyBytes.IndexOf((byte)0);
            if (end is <= 0 or > 64) return null;
            var key = Encoding.ASCII.GetString(keyBytes[..end]);
            var raw = data.Slice((int)valueStart, (int)length);
            var value = format == 0x0404 && raw.Length >= 4
                ? BinaryPrimitives.ReadUInt32LittleEndian(raw).ToString(CultureInfo.InvariantCulture)
                : Encoding.UTF8.GetString(raw).TrimEnd('\0').Trim();
            fields.Add(new(key, value));
        }
        return fields;
    }
}
