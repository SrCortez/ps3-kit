using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;
using PS3Kit.Core.WebMan;

namespace PS3Kit.Core.Tests.Items;

/// <summary>Two consoles must not be confused: the record of what was sent is what authorises deleting.</summary>
public sealed class ConsoleScopeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-scope-" + Guid.NewGuid().ToString("N"));
    private string Reg => Path.Combine(_dir, "enviados.json");

    public ConsoleScopeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void ConsoleId_IsStable_DiffersPerConsole_AndDoesNotContainTheAddress()
    {
        const string page = "IDPS EID0: 00<br>MAC Addr : <b>A0:B1:C2:D3:E4:F5</b> - 192.168.0.50 LAN";
        var id = PageParser.ConsoleId(page)!;

        Assert.Equal(12, id.Length);
        Assert.Equal(id, PageParser.ConsoleId(page.ToLowerInvariant().Replace("mac addr", "MAC Addr")));
        Assert.NotEqual(id, PageParser.ConsoleId(page.Replace("F5", "F6")));
        Assert.DoesNotContain("a0b1", id);
        Assert.Null(PageParser.ConsoleId("sem endereço"));
        Assert.Null(PageParser.ConsoleId("MAC Addr : 00:00:00:00:00:00"));
        Assert.Null(PageParser.Info(WebMan.PageParserTests.Fixture("cpursx-installing-real-14750e.html")).ConsoleId);   // the sample has it zeroed
    }

    [Fact]
    public void WhatWasSentToOneConsole_IsNotOursOnAnother()
    {
        var registry = new SentRegistry(Reg);
        registry.Use("aaaaaaaaaaaa");
        registry.Add("/dev_hdd0/PS3ISO/Jogo.iso", 10);

        registry.Use("bbbbbbbbbbbb");
        Assert.False(registry.IsOurs("/dev_hdd0/PS3ISO/Jogo.iso"));
        registry.Remove("/dev_hdd0/PS3ISO/Jogo.iso");   // removing here does not touch the other console's line

        var reopened = new SentRegistry(Reg);
        reopened.Use("aaaaaaaaaaaa");
        Assert.True(reopened.IsOurs("/dev_hdd0/PS3ISO/Jogo.iso"));
    }

    [Fact]
    public void OldRecordWithoutOwner_GoesToTheFirstConsoleSeen_AndOnlyToIt()
    {
        File.WriteAllText(Reg, """{"/dev_hdd0/packages/a.pkg":5}""");
        var registry = new SentRegistry(Reg);
        Assert.True(registry.IsOurs("/dev_hdd0/packages/a.pkg"));   // no console known yet: as before

        registry.Use("aaaaaaaaaaaa");
        Assert.True(registry.IsOurs("/dev_hdd0/packages/a.pkg"));
        registry.Use("bbbbbbbbbbbb");
        Assert.False(registry.IsOurs("/dev_hdd0/packages/a.pkg"));
        registry.Use(null);
        Assert.False(registry.IsOurs("/dev_hdd0/packages/a.pkg"));   // an unidentified console inherits nothing
    }

    [Fact]
    public void Journal_RemembersWhichConsoleTheQueueWasFor()
    {
        var path = Path.Combine(_dir, "fila.json");
        var journal = new QueueJournal(path);
        Assert.Null(journal.SavedConsoleId);
        journal.UseConsole("aaaaaaaaaaaa");
        journal.Begin([new QueueItem(@"C:\\fila\\a.pkg", ItemKind.Package, "K", "A", 1, 5, ItemClassifier.PackageDir)]);

        Assert.Equal("aaaaaaaaaaaa", new QueueJournal(path).SavedConsoleId);
    }
}
