using System.IO;
using PS3Kit.App.Demo;
using PS3Kit.App.Errors;

namespace PS3Kit.App.Tests;

[Collection(SharedRecords.Name)]
public class DemoTests
{
    [Fact]
    public void Prepare_KeepsTheRealRecordsOut_AndForgetsTheLastDemo_ButNotItsSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ps3kit-demo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var f in new[] { "fila.json", "enviados.json", "enviados.origem.json", "config.json" }) File.WriteAllText(Path.Combine(dir, f), "{}");
            DemoFiles.Prepare(dir);
            Assert.Equal(["config.json"], Directory.GetFiles(dir).Select(Path.GetFileName));
            Assert.StartsWith(dir, SendLog.Default.Path);
            Assert.StartsWith(dir, ErrorLog.Default.Folder);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Prepare_WithNoFolderYet_IsFine() =>
        DemoFiles.Prepare(Path.Combine(Path.GetTempPath(), "ps3kit-demo-" + Guid.NewGuid().ToString("N")));

    [Fact]
    public void SampleNames_FollowTheLanguage()
    {
        try
        {
            Language.Apply(Language.English);
            Assert.Equal(["Sample Game", "Stuck Game", "Blue Theme"], DemoNetwork.SampleItems().Select(i => i.Title).Distinct());
            Language.Apply(Language.Spanish);
            Assert.Equal(["Juego de ejemplo", "Juego atascado", "Tema azul"], DemoNetwork.SampleItems().Select(i => i.Title).Distinct());
        }
        finally { Language.Apply(Language.Portuguese); }
        Assert.Equal(["Jogo de Exemplo", "Jogo Travado", "Tema Azul"], DemoNetwork.SampleItems().Select(i => i.Title).Distinct());
    }
}
