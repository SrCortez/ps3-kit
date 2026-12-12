using PS3Kit.Core.Items;

namespace PS3Kit.Core.Tests.Items;

public sealed class SentRegistryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-" + Guid.NewGuid().ToString("N"));
    private string Json => Path.Combine(_dir, "sub", "enviados.json");

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    [Fact]
    public void Registry_UnknownPath_IsNotOurs()
    {
        var r = new SentRegistry(Json);
        Assert.False(r.IsOurs("/dev_hdd0/packages/x.pkg"));
    }

    [Fact]
    public void Registry_AddPersistsAcrossInstances_AndIsCaseSensitive()
    {
        new SentRegistry(Json).Add("/dev_hdd0/packages/x.pkg", 123);
        var r2 = new SentRegistry(Json);
        Assert.True(r2.IsOurs("/dev_hdd0/packages/x.pkg"));
        Assert.False(r2.IsOurs("/dev_hdd0/packages/X.pkg"));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Json)!, "*.tmp"));
    }

    [Fact]
    public void Registry_Remove_Forgets()
    {
        var r = new SentRegistry(Json);
        r.Add("/a/b.pkg", 1);
        r.Remove("/a/b.pkg");
        Assert.False(r.IsOurs("/a/b.pkg"));
        Assert.False(new SentRegistry(Json).IsOurs("/a/b.pkg"));
    }

    [Fact]
    public void Registry_CorruptFile_StartsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Json)!);
        File.WriteAllText(Json, "{ nao e json");
        Assert.False(new SentRegistry(Json).IsOurs("/a"));
    }

    [Fact]
    public void RecordThatCannotBeReadRightNow_IsNotReplacedByAnEmptyOne()
    {
        var dir = Directory.CreateTempSubdirectory("ps3kit-reg").FullName;
        try
        {
            var file = Path.Combine(dir, "enviados.json");
            new SentRegistry(file).Add("/dev_hdd0/packages/a.pkg", 10);
            var before = File.ReadAllText(file);

            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var blind = new SentRegistry(file);
                blind.Add("/dev_hdd0/packages/b.pkg", 20);
                Assert.True(blind.IsOurs("/dev_hdd0/packages/b.pkg"));   // still valid for this run
            }

            Assert.Equal(before, File.ReadAllText(file));
            Assert.True(new SentRegistry(file).IsOurs("/dev_hdd0/packages/a.pkg"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
