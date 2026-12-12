using System.Buffers.Binary;
using System.Text;

namespace PS3Kit.Core.Items;

/// <summary>De que console é uma imagem de disco, pelo que está escrito nela. Unknown = não deu para afirmar.</summary>
public enum DiscSystem { Unknown, Ps3, Psp, Ps2, Ps1 }

/// <summary>
/// Lê só os setores de identificação do começo do arquivo: o texto "PlayStation3" (PS3), o identificador de sistema do
/// descritor de volume ("PSP GAME", "PLAYSTATION") e, para separar PS1 de PS2, o SYSTEM.CNF da raiz (BOOT2 = PS2).
/// Vale para imagem de setor de 2048 bytes (.iso) e de 2352 (.bin). Nunca lança: arquivo ilegível ou estranho = Unknown.
/// </summary>
public static class IsoSniffer
{
    private const int MaxDirBytes = 16 * 2048;
    private const int MaxCnfBytes = 2048;

    public static DiscSystem Detect(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (Ascii(fs, 0x800, 12) == "PlayStation3") return DiscSystem.Ps3;
            // Setor "cozido" (2048 bytes) e depois "cru" (2352 bytes, com 24 de cabeçalho por setor).
            return Volume(fs, 2048, 0) ?? Volume(fs, 2352, 24) ?? DiscSystem.Unknown;
        }
        catch (IOException) { return DiscSystem.Unknown; }
        catch (UnauthorizedAccessException) { return DiscSystem.Unknown; }
    }

    private static DiscSystem? Volume(FileStream fs, int sectorSize, int dataOffset)
    {
        var pvd = Read(fs, 16L * sectorSize + dataOffset, 2048);
        if (pvd is null || pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001") return null;

        var system = Encoding.ASCII.GetString(pvd, 8, 32).Trim();
        if (system == "PSP GAME") return DiscSystem.Psp;
        if (system != "PLAYSTATION") return null;

        // Registro da pasta raiz, no descritor: onde ela começa (setor) e o tamanho.
        var rootLba = BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 2));
        var rootSize = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(pvd.AsSpan(156 + 10)), MaxDirBytes);
        var cnf = FindFile(fs, sectorSize, dataOffset, rootLba, rootSize, "SYSTEM.CNF");
        if (cnf is null) return null;
        var text = Encoding.ASCII.GetString(cnf);
        if (text.Contains("BOOT2", StringComparison.OrdinalIgnoreCase)) return DiscSystem.Ps2;
        return text.Contains("BOOT", StringComparison.OrdinalIgnoreCase) ? DiscSystem.Ps1 : null;
    }

    /// <summary>Procura um arquivo na pasta (um registro atrás do outro; registro de tamanho 0 = pular para o setor seguinte).</summary>
    private static byte[]? FindFile(FileStream fs, int sectorSize, int dataOffset, uint dirLba, int dirSize, string name)
    {
        for (var sector = 0; sector * 2048 < dirSize; sector++)
        {
            var dir = Read(fs, (dirLba + sector) * (long)sectorSize + dataOffset, 2048);
            if (dir is null) return null;
            for (var at = 0; at < 2048 && dir[at] != 0; at += dir[at])
            {
                int length = dir[at], nameLength = at + 32 < 2048 ? dir[at + 32] : 0;
                if (length < 34 || at + 33 + nameLength > 2048) return null;
                var entry = Encoding.ASCII.GetString(dir, at + 33, nameLength);
                if (!entry.Equals(name, StringComparison.OrdinalIgnoreCase) && !entry.StartsWith(name + ";", StringComparison.OrdinalIgnoreCase)) continue;
                var lba = BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(at + 2));
                var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(dir.AsSpan(at + 10)), MaxCnfBytes);
                return Read(fs, lba * (long)sectorSize + dataOffset, size);
            }
        }
        return null;
    }

    private static string? Ascii(FileStream fs, long offset, int count) =>
        Read(fs, offset, count) is { } b ? Encoding.ASCII.GetString(b) : null;

    private static byte[]? Read(FileStream fs, long offset, int count)
    {
        if (count <= 0 || offset < 0 || offset + count > fs.Length) return null;
        var buf = new byte[count];
        fs.Position = offset;
        return fs.ReadAtLeast(buf, count, throwOnEndOfStream: false) == count ? buf : null;
    }
}
