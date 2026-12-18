namespace PS3Kit.Core.Items;

/// <summary>
/// As pastas em que o webMAN MOD procura ROMs: <c>/dev_hdd0/ROMS/&lt;SISTEMA&gt;/</c>. Os nomes vêm do código do próprio
/// webMAN MOD (include/scan/games_xml.h, conferido em 17/12/2026, versão 1.47.50h); o lançador dele escolhe o emulador
/// por esse nome. Ficam de fora as pastas de disco de PlayStation, que têm lugar próprio.
/// </summary>
public static class RomFolders
{
    public const string RomsDir = "/dev_hdd0/ROMS/";

    private static readonly HashSet<string> Systems = new(
        ("2048 CAP32 MAME MAME2000 MAME2003 MIDWAY MAMEPLUS FBA FBA2012 FBNEO ATARI ATARI2600 STELLA ATARI800 ATARI5200 ATARI7800 "
        + "JAGUAR LYNX HANDY HATARI CANNONBALL NXENGINE COLECO AMIGA CD32 VICE X64 X64SC X64DTV XSCPU64 X128 XCBM2 XPET XPLUS4 XVIC "
        + "DOSBOX GME GW DOOM QUAKE JAVAME JUMP O2EM INTV MSX FMSX MSX2 BMSX NEOCD NEO NEOGEO PCE PCECD PCFX SGX NGP NGPC N64 NES "
        + "FCEUMM NESTOPIA QNES GB GBC GAMBATTE TGBDUAL GBA VBA MGBA VBOY PALM POKEMINI SCUMMVM GENESIS GEN SEGACD MEGAD MEGADRIVE "
        + "GG GEARBOY MASTER PICO SG1000 FUSE ZX81 SNES MSNES SNES9X SNES9X2005 SNES9X2010 SNES9X_NEXT THEODORE VECX WSWAM WSWAMC").Split(' '),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Nomes por extenso que as pessoas dão às pastas.</summary>
    private static readonly Dictionary<string, string> FullNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Super Nintendo"] = "SNES", ["Nintendo 64"] = "N64", ["Game Boy"] = "GB", ["Game Boy Color"] = "GBC",
        ["Game Boy Advance"] = "GBA", ["Mega Drive"] = "MEGADRIVE", ["Master System"] = "MASTER", ["Game Gear"] = "GG",
        ["Sega CD"] = "SEGACD", ["Mega CD"] = "SEGACD", ["Neo Geo"] = "NEOGEO", ["PC Engine"] = "PCE", ["Atari 2600"] = "ATARI2600",
    };

    /// <summary>Extensões que o webMAN reconhece como ROM (roms_extensions.txt, do instalador dele).</summary>
    private static readonly HashSet<string> Extensions = new(
        (".CUE.CCD.BIN.ISO.IMG.CHD.ZIP.7Z.RAR.NES.GB.GBC.GBA.SMC.FIG.SFC.FDS.UNF.UNIF.MD.SMD.GEN.32X.SMS.GG.SG.CGB.SGB.DMG.Z64.V64.N64"
        + ".IOS.FLAC.NGP.NGC.NGPC.NPC.PCE.SGX.VB.VBOY.WS.WSC.PC2.EXE.WAD.IWAD.PAK.GD3.GD7.DX2.BSX.SWC.JAR.TOC.CONF.A26.LUA.ADF.DMS.FDI"
        + ".IPF.UAE.A78.MGW.LNX.O.VEC.J64.JAG.PRG.ABS.COF.XFD.XEX.ADZ.HDF.HDZ.LHA.SLAVE.INFO.NRG.MDS.RP9.MDX.BMS.68K.SGD.M3U.COM.BAT.CMD"
        + ".AGB.ST.MIN.COL.DSK.MX1.MX2.ROM.CAS.RI.SC.D64.D71.D80.D81.D82.G64.G41.X64.T64.TAP.P00.CRT.GZ.D6Z.D7Z.D8Z.G6Z.G4Z.X6Z.VFL.VSF"
        + ".NIB.NBZ.D2M.D4M.20.40.60.A0.B0.ATR.CDM.A52.ATX.CAR.P.TZX.T81.GAME.88.INT.SNA.CDT.VOC.CPR.Z80.RZX.SCL.TRD.MSA.STX.DIM.FD.SAP"
        + ".K7.M7.M5.PRC.PQA.DAT.AY.GBS.GYM.HES.KSS.NSF.NSFE.SPC.VGM.VGZ").Split('.', StringSplitOptions.RemoveEmptyEntries).Select(e => "." + e),
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Só extensões de um sistema só: arquivo solto com elas dispensa a pasta.</summary>
    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".smc"] = "SNES", [".sfc"] = "SNES", [".nes"] = "NES", [".fds"] = "NES", [".unif"] = "NES", [".gb"] = "GB", [".gbc"] = "GBC",
        [".gba"] = "GBA", [".md"] = "MEGADRIVE", [".smd"] = "MEGADRIVE", [".gen"] = "MEGADRIVE", [".sms"] = "MASTER", [".gg"] = "GG",
        [".n64"] = "N64", [".z64"] = "N64", [".v64"] = "N64", [".pce"] = "PCE", [".ngp"] = "NGP", [".ngc"] = "NGPC",
        [".a26"] = "ATARI2600", [".a78"] = "ATARI7800", [".lnx"] = "LYNX",
    };

    /// <summary>O sistema que uma pasta representa, pelo nome dela, do jeito que o webMAN escreve; null se não é um deles.</summary>
    public static string? SystemOfFolder(string folderName)
    {
        var name = folderName.Trim();
        return Systems.TryGetValue(name, out var system) ? system : FullNames.GetValueOrDefault(name);
    }

    public static bool HasRomExtension(string fileName) => Extensions.Contains(Path.GetExtension(fileName));

    /// <summary>O sistema de um arquivo solto, quando a extensão não deixa dúvida. ".md" também é texto: só vale com a marca da Sega dentro.</summary>
    public static string? SystemOfFile(string path)
    {
        if (ByExtension.GetValueOrDefault(Path.GetExtension(path)) is not { } system) return null;
        return !Path.GetExtension(path).Equals(".md", StringComparison.OrdinalIgnoreCase) || HasSegaMark(path) ? system : null;
    }

    private static bool HasSegaMark(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            var head = new byte[0x110];
            return f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
                && System.Text.Encoding.ASCII.GetString(head, 0x100, 16).Contains("SEGA", StringComparison.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Um arquivo direto na pasta de um sistema (<c>/dev_hdd0/ROMS/SNES/Jogo.sfc</c>), sem subir de pasta.</summary>
    internal static bool IsRomFile(string path) =>
        path.StartsWith(RomsDir, StringComparison.Ordinal) && path[RomsDir.Length..].Split('/') is [var system, { Length: > 0 }]
        && Systems.Contains(system);
}
