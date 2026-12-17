using System.Reflection;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.WebMan;

public class PageParserTests
{
    internal static string Fixture(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    [Fact]
    public void FreeGb_ReadsDecimal() => Assert.Equal(230.5, PageParser.FreeGb("HDD: 230.5 GB"));

    [Fact]
    public void FreeGb_SkipsTagsAndNbsp() =>
        Assert.Equal(230.5, PageParser.FreeGb(Fixture("cpursx-basic.html")));

    [Fact]
    public void FreeGb_CommaIsThousandsInCpursx() =>
        Assert.Equal(1024.5, PageParser.FreeGb(Fixture("cpursx-thousands.html")));

    [Fact]
    public void FreeGb_FallbackListing()
    {
        Assert.Equal(230.5, PageParser.FreeGb(Fixture("listing-packages.html")));
        Assert.Equal(12.5, PageParser.FreeGb(Fixture("listing-game.html")));
    }

    [Fact]
    public void FreeGb_Missing_ReturnsNull() => Assert.Null(PageParser.FreeGb("<html>nada aqui</html>"));

    [Fact]
    public void Listing_DecodesPlusAndPercent()
    {
        var list = PageParser.Listing(
            "<a href=\"/install.ps3/dev_hdd0/packages/Jogo+%C3%A9+%2B.pkg\">1 MB</a>");
        Assert.Equal("Jogo é +.pkg", Assert.Single(list).Name);
    }

    [Fact]
    public void Listing_Packages_FilesFoldersAndSizes()
    {
        var list = PageParser.Listing(Fixture("listing-packages.html"));
        Assert.Equal(4, list.Count);
        Assert.Equal(new RemoteEntry("Pasta Exemplo", null, true), list[0]);
        Assert.Equal(new RemoteEntry("Jogo Exemplo é.pkg", 1_610_612_736, false), list[1]);
        Assert.Equal(new RemoteEntry("Parte Pequena.pkg", 524_288, false), list[2]);
        Assert.Equal(new RemoteEntry("Dlc Grande.pkg", 8_589_934_592, false), list[3]);
    }

    [Fact]
    public void Listing_Game_FoldersAndPlainFile()
    {
        var list = PageParser.Listing(Fixture("listing-game.html"));
        Assert.Equal(["AAAA00001", "BBBB00002", "notas.txt"], list.Select(e => e.Name));
        Assert.True(list[0].IsFolder);
        Assert.Equal(new RemoteEntry("notas.txt", 2048, false), list[2]);
    }

    [Fact]
    public void Listing_RealGameRoot_FoldersOnce_WithDates()
    {
        var list = PageParser.Listing(Fixture("listing-game-real-14750e.html"));
        Assert.Equal(["BLES00000", "NPEB00000", "PKGLAUNCH", "PS2CONFIG", "PS3XPLOIT", "RELOADXMB", "XMBMANPLS"], list.Select(e => e.Name));
        Assert.All(list, e => Assert.True(e.IsFolder));
        Assert.Equal(new DateTime(2026, 12, 11, 22, 49, 0), list[0].Modified);
    }

    [Fact]
    public void Listing_RealPackages_OneFileWithSizeAndDate()
    {
        var e = Assert.Single(PageParser.Listing(Fixture("listing-packages-real-14750e.html")));
        Assert.Equal(new RemoteEntry("Programa_Exemplo.pkg", 1678 * 1024, false, new DateTime(2026, 12, 11, 21, 33, 0)), e);
    }

    [Fact]
    public void Listing_RealGameFolder_FilesAndFolders()
    {
        var list = PageParser.Listing(Fixture("listing-gamedir-real-14750e.html"));
        Assert.Equal(["PS3_GAME", "USRDIR", "PARAM.SFO", "ICON0.PNG"], list.Select(e => e.Name));
        Assert.True(list[0].IsFolder);
        Assert.Equal(1040, list[2].SizeBytes);
        Assert.False(list[2].IsFolder);
        Assert.Equal(4266, list[3].SizeBytes);
    }

    [Fact]
    public void FreeGb_RealListing() => Assert.Equal(194.1, PageParser.FreeGb(Fixture("listing-packages-real-14750e.html")));

    [Theory]
    [InlineData("5:24:51", 5)]
    [InlineData("30:24:51", 30)]   // on for more than a day: it is hours, not days
    [InlineData("123:24:51", 123)]
    public void Status_Uptime_HoursGoPastTwentyFour(string shown, int hours) =>
        Assert.Equal(new TimeSpan(hours, 24, 51), PageParser.Status($"<label title=\"Startup\">x</label> {shown}").Uptime);

    [Fact]
    public void Status_RealPageDuringInstall_ReadsEveryField()
    {
        var s = PageParser.Status(Fixture("cpursx-installing-real-14750e.html"));

        Assert.Equal(54, s.CpuC);
        Assert.Equal(68, s.CpuMaxC);
        Assert.Equal(59, s.RsxC);
        Assert.Equal(29, s.FanPercent);
        Assert.Equal(190.8, s.FreeGb);
        Assert.Equal(new TimeSpan(5, 24, 51), s.Uptime);
        Assert.Equal("Installing PKG", s.Activity);
        Assert.True(s.IsInstalling);
    }

    [Fact]
    public void Status_RealPageIdle_NoActivity()
    {
        var s = PageParser.Status(Fixture("cpursx-real-14750e.html"));

        Assert.Equal(54, s.CpuC);
        Assert.Equal(60, s.RsxC);
        Assert.Equal(35, s.FanPercent);
        Assert.Null(s.Activity);
        Assert.False(s.IsInstalling);
    }

    [Fact]
    public void Status_DegreeSignLostInDecoding_StillReadsCelsius()
    {
        var s = PageParser.Status("<a>CPU: 54\uFFFDC (MAX: 68\uFFFDC)<br>RSX: 59\uFFFDC</a><hr><a>CPU: 129\uFFFDF (MAX: 154\uFFFDF)<br>RSX: 138\uFFFDF</a>");
        Assert.Equal((54, 68, 59), (s.CpuC, s.CpuMaxC, s.RsxC));
    }

    [Fact]
    public void Status_UnknownPage_EverythingNull_NoThrow() =>
        Assert.Equal(new ConsoleStatus(null, null, null, null, null, null, null), PageParser.Status("<html>outra coisa</html>"));

    [Fact]
    public void Info_RealPage_ReadsEdition()
    {
        var info = PageParser.Info(Fixture("cpursx-real-14750e.html"));
        Assert.Equal("Full", info.Edition);
        Assert.False(info.IsReducedEdition);
    }

    [Theory]
    [InlineData("webMAN 1.47.48 MOD - Simple Web Server [Lite]", "Lite", true)]
    [InlineData("webMAN 1.47.48 MOD - Simple Web Server [Standard]", "Standard", true)]
    [InlineData("wMAN MOD 1.47 [Rebug-PS3MAPI]", "Rebug-PS3MAPI", false)]
    [InlineData("webMAN 1.47.48 MOD [<a href=\"/\">Arquivos</a>]", null, false)]
    public void Info_Edition(string page, string? edition, bool reduced)
    {
        var info = PageParser.Info(page);
        Assert.Equal(edition, info.Edition);
        Assert.Equal(reduced, info.IsReducedEdition);
    }

    [Fact]
    public void Listing_Empty_ReturnsEmpty() => Assert.Empty(PageParser.Listing("<html></html>"));

    [Fact]
    public void Info_ReadsVersion()
    {
        var info = PageParser.Info(Fixture("cpursx-basic.html"));
        Assert.Equal("1.47.50", info.Version);
        Assert.Equal("4.93 HEN", info.Firmware);
        Assert.Equal(230.5, info.FreeGb);
    }

    [Fact]
    public void Info_RealPage_14750e()
    {
        // Página capturada de um PS3 real (webMAN 1.47.50e, HEN), com IDs, MAC e IP trocados por genéricos.
        var info = PageParser.Info(Fixture("cpursx-real-14750e.html"));
        Assert.Equal("1.47.50", info.Version);
        Assert.Equal("4.93 CEX", info.Firmware);
        Assert.Equal(205.4, info.FreeGb);
        // The real page writes "4.93 CEX PS3HEN 3.6.0": the firmware alone does not say the console runs HEN.
        Assert.True(info.Hen);
        Assert.False(PageParser.Info("<html>webMAN MOD 1.47 Firmware: 4.92 CEX<br></html>").Hen);
        Assert.True(PageParser.Info(Fixture("cpursx-basic.html")).Hen);
        Assert.True(PageParser.LooksLikeWebMan(Fixture("cpursx-real-14750e.html")));
    }

    [Fact]
    public void LooksLikeWebMan_RouterPage_IsFalse() =>
        // Roteador que responde 200 a qualquer caminho (visto num Zyxel): não pode virar "PS3".
        Assert.False(PageParser.LooksLikeWebMan(
            "<html><head><title>.::Welcome to the Web-Based Configurator::.</title></head><body><div id=app></div></body></html>"));

    [Fact]
    public void Info_Absent_IsNull()=> Assert.Equal(new WebManInfo(null, null, null), PageParser.Info("<html></html>"));

    [Fact]
    public void Listing_DecodesAmpersandEntity()
    {
        var list = PageParser.Listing(
            "<a href=\"/install.ps3/dev_hdd0/packages/A+&amp;+B.pkg\">1 MB</a>" +
            "<a href=\"/install.ps3/dev_hdd0/packages/C+%26+D.pkg\">1 MB</a>");
        Assert.Equal(["A & B.pkg", "C & D.pkg"], list.Select(e => e.Name));
    }

    [Fact]
    public void Listing_KeepsHashAndQuestion()
    {
        var list = PageParser.Listing(
            "<a href=\"/install.ps3/dev_hdd0/packages/A+%23+B.pkg\">1 MB</a>" +
            "<a href=\"/install.ps3/dev_hdd0/packages/A+#1?.pkg\">1 MB</a>");
        Assert.Equal(["A # B.pkg", "A #1?.pkg"], list.Select(e => e.Name));
    }

    [Fact]
    public void Listing_OneAndElevenAreDistinct()
    {
        var list = PageParser.Listing(
            "<a href=\"/install.ps3/dev_hdd0/packages/1+-+X.pkg\">1 MB</a>" +
            "<a href=\"/install.ps3/dev_hdd0/packages/11+-+X.pkg\">2 MB</a>");
        Assert.Equal(2, list.Count);
        Assert.Equal("1 - X.pkg", list[0].Name);
        Assert.Equal("11 - X.pkg", list[1].Name);
    }}
