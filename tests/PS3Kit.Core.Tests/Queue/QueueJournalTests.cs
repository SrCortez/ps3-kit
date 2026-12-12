using PS3Kit.Core.Items;
using PS3Kit.Core.Queue;

namespace PS3Kit.Core.Tests.Queue;

public sealed class QueueJournalTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-j-" + Guid.NewGuid().ToString("N"));
    private string File1 => Path.Combine(_dir, "fila.json");

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static QueueItem Pkg(string game, int part) =>
        new($@"C:\x\{part} - {game}.pkg", ItemKind.Package, game, game, part, 1000, ItemClassifier.PackageDir);

    [Fact]
    public void NoFile_IsEmpty()
    {
        var j = new QueueJournal(File1);
        Assert.Empty(j.Load());
        Assert.False(j.HasUnfinished);
    }

    [Fact]
    public void Begin_ThenSet_SurvivesReopen()
    {
        var j = new QueueJournal(File1);
        j.Begin([Pkg("A", 1), Pkg("A", 2)]);
        j.Set(Pkg("A", 1), JournalPhase.Sending, "1 - A.pkg");
        j.Set(Pkg("A", 1), JournalPhase.InstallRequested);   // o nome anotado fica

        var again = new QueueJournal(File1).Load();
        Assert.Equal(2, again.Count);
        Assert.Equal(JournalPhase.InstallRequested, again[0].Phase);
        Assert.Equal("1 - A.pkg", again[0].RemoteName);
        Assert.Equal(JournalPhase.Waiting, again[1].Phase);
        Assert.Equal(Pkg("A", 2), again[1].ToItem());
        Assert.True(new QueueJournal(File1).HasUnfinished);
    }

    [Fact]
    public void AllFinal_HasNothingUnfinished()
    {
        var j = new QueueJournal(File1);
        j.Begin([Pkg("A", 1), Pkg("B", 1), Pkg("C", 1), Pkg("D", 1)]);
        j.Set(Pkg("A", 1), JournalPhase.Done);
        j.Set(Pkg("B", 1), JournalPhase.Failed);
        j.Set(Pkg("C", 1), JournalPhase.Skipped);
        j.Set(Pkg("D", 1), JournalPhase.Unconfirmed);
        Assert.False(j.HasUnfinished);
    }

    [Fact]
    public void Clear_RemovesFile()
    {
        var j = new QueueJournal(File1);
        j.Begin([Pkg("A", 1)]);
        Assert.True(File.Exists(File1));
        j.Clear();
        Assert.False(File.Exists(File1));
        Assert.Empty(new QueueJournal(File1).Load());
    }

    [Theory]
    [InlineData("isto não é json")]
    [InlineData("{\"Version\":99,\"Entries\":[]}")]
    [InlineData("{\"Version\":1}")]
    [InlineData("{\"Version\":1,\"Entries\":[{\"LocalPath\":\"\",\"RemoteDir\":\"/d/\"},null]}")]
    [InlineData("{\"Version\":1,\"Entries\":[{\"LocalPath\":\"C:\\\\a.pkg\",\"RemoteDir\":\"/d/\",\"Phase\":\"Inventada\"}]}")]
    public void BrokenOrForeignFile_IsTreatedAsNoJournal(string content)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File1, content);
        Assert.Empty(new QueueJournal(File1).Load());
    }

    [Fact]
    public void Set_UnknownItem_IsIgnored()
    {
        var j = new QueueJournal(File1);
        j.Begin([Pkg("A", 1)]);
        j.Set(Pkg("Z", 9), JournalPhase.Done);
        Assert.Equal(JournalPhase.Waiting, Assert.Single(j.Load()).Phase);
    }

    [Fact]
    public void FileIsReadable_PhasesAsNames_NoLeftoverTempFiles()
    {
        var j = new QueueJournal(File1);
        j.Begin([Pkg("A", 1)]);
        j.Set(Pkg("A", 1), JournalPhase.Sent, "1 - A.pkg");
        Assert.Contains("\"Sent\"", File.ReadAllText(File1));
        Assert.Equal(["fila.json"], Directory.GetFiles(_dir).Select(Path.GetFileName));
    }

    [Fact]
    public void UnwritableFolder_NeverThrows()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "bloqueio"), "");
        var j = new QueueJournal(Path.Combine(_dir, "bloqueio", "fila.json"));   // a "pasta" é um arquivo
        j.Begin([Pkg("A", 1)]);
        j.Set(Pkg("A", 1), JournalPhase.Done);
        j.Clear();
    }
}
