using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.App.Views;
using PS3Kit.Core.Items;
using PS3Kit.Core.WebMan;

namespace PS3Kit.App.Tests;

/// <summary>
/// Every screen is built and laid out with the program's own styles, so a style or converter name that does not exist is caught
/// here and not when the person opens the screen. With PS3KIT_SCREENS set to a folder, each screen is also saved there as an image.
/// </summary>
[Collection(SharedRecords.Name)]
public sealed class ViewsLoadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps3kit-views-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (DirectoryNotFoundException) { }
    }

    private sealed class NoShell : IShellService
    {
        public void OpenFolder(string path) { }
        public void OpenPage(string url) { }
    }

    /// <summary>Two made-up themes, one with everything and one with the least the catalogue allows.</summary>
    private sealed class SampleThemes : PS3Kit.Core.Themes.IThemeSource
    {
        public Task<IReadOnlyList<PS3Kit.Core.Themes.ThemeEntry>> ListAsync(string language, CancellationToken ct) => Task.FromResult<IReadOnlyList<PS3Kit.Core.Themes.ThemeEntry>>(
        [
            new("exemplo", "Tema de Exemplo", "Fulano", "CC BY 4.0", "1.1", "Cidade", "Um beco na chuva, com letreiros acesos.", true, false,
                "Exemplo.p3t", 875_766, new string('a', 64), new Uri("https://temas.example/arquivos/Exemplo.p3t"), new Uri("https://temas.example/amostras/exemplo/ps3.jpg"), new Uri("https://temas.example/tema/exemplo/")),
            new("simples", "Tema Simples", "", "CC0", null, "", "", false, true,
                "Simples.p3t", 120_000, new string('b', 64), new Uri("https://temas.example/arquivos/Simples.p3t"), null, null),
        ]);

        public Task<byte[]?> PreviewAsync(PS3Kit.Core.Themes.ThemeEntry theme, CancellationToken ct)
        {
            // A real image, so the screen is laid out with the preview in place.
            var bitmap = new RenderTargetBitmap(320, 180, 96, 96, PixelFormats.Pbgra32);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var kept = new MemoryStream();
            encoder.Save(kept);
            return Task.FromResult<byte[]?>(kept.ToArray());
        }

        public Task<string> DownloadAsync(PS3Kit.Core.Themes.ThemeEntry theme, string folder, IProgress<double>? progress, CancellationToken ct) => throw new NotSupportedException();
    }

    [Fact]
    public void EveryScreen_BuildsAndLaysOut()
    {
        Exception? failure = null;
        List<string> headerOutside = [];
        var built = new List<string>();
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                var app = new App();
                app.InitializeComponent();   // the styles and converters of App.xaml, without starting the program

                var net = new FakeNetwork();
                net.Web.GameFolders = ["BLUS12345"];
                net.Web.Page = _ => "<font>Status:  Installing PKG</font><a>CPU: 54°C (MAX: 68°C)<br>RSX: 59°C</a><a href=\"/dev_hdd0\">HDD:  4.8 GB Livres</a>"
                    + "<a>Cooler:  29% (0x4C)</a><a><label title=\"Startup\"></label> 05:24:51</a>";
                var dialogs = new FakeDialogs();
                var config = new AppConfig(Path.Combine(_dir, "config.json"));
                config.SaveFtpLogin(new FtpLogin("fulano", "x"));

                var connect = new ConnectViewModel(net, config, dialogs) { Ip = "192.168.0.50" };
                Show("conectar", new ConnectView { DataContext = connect });

                var queue = new QueueViewModel(net, new SentRegistry(Path.Combine(_dir, "enviados.json")), dialogs, new NoTaskbar(), new AwakeCounter().Start);
                queue.Attach(net.Session);
                queue.InstalledCheck.GetAwaiter().GetResult();
                queue.AddItems([
                    new QueueItem(@"C:\fila\1 - Jogo de Exemplo.pkg", ItemKind.Package, "K1", "Jogo de Exemplo", 1, 3L << 30, ItemClassifier.PackageDir),
                    new QueueItem(@"C:\fila\2 - Jogo de Exemplo.pkg", ItemKind.Package, "K1", "Jogo de Exemplo", 2, 1L << 30, ItemClassifier.PackageDir),
                    new QueueItem(@"C:\fila\Tema.p3t", ItemKind.Theme, "K2", "Tema", 1, 5 << 20, "/dev_hdd0/theme"),
                ]);
                queue.Games[0].Note = string.Format(Format.PtBr, Strings.Queue_AlreadyOnPs3, "BLUS12345");
                Show("fila", new QueueView { DataContext = queue });

                var console = new ConsoleViewModel(dialogs, new NoShell(), config, () => false, now: () => new DateTime(2026, 12, 11, 21, 40, 5));
                console.Attach(new Ps3Session("192.168.0.50", net.Web, new WebManInfo("1.47.50e", "4.92", 200, "Full"), []));
                console.RefreshAsync().GetAwaiter().GetResult();
                Show("console", new ConsoleView { DataContext = console });

                var libNet = new FakeNetwork();
                libNet.Web.Dirs = new()
                {
                    ["/dev_hdd0/game"] = [new("BLUS12345", null, true, new DateTime(2026, 11, 2))],
                    ["/dev_hdd0/PS3ISO"] = [new("Jogo de Exemplo.iso", 7L << 30, false, new DateTime(2026, 12, 1)), new("Outro Jogo.iso", 3L << 30, false, new DateTime(2026, 12, 5))],
                    ["/dev_hdd0/packages"] = [new("Pacote.pkg", 40 << 20, false, new DateTime(2026, 12, 11))],
                };
                libNet.Web.Page = url => url.StartsWith("/view.ps3", StringComparison.Ordinal)
                    ? "<table><tr><td align=top>TITLE<td>Jogo Instalado</tr></table>" : "Size: 11.1 GB (11,885,465,517 bytes)";
                var sent = new SentRegistry(Path.Combine(Path.GetTempPath(), "ps3kit-views-" + Guid.NewGuid().ToString("N") + ".json"));
                sent.Add("/dev_hdd0/PS3ISO/Outro Jogo.iso", 3L << 30);
                var library = new LibraryViewModel(dialogs, sent, () => false);
                library.Attach(libNet.Session);
                library.LoadAsync().GetAwaiter().GetResult();
                library.Details.GetAwaiter().GetResult();
                Show("biblioteca", new LibraryView { DataContext = library });

                var programs = new ProgramsViewModel(dialogs, new NoShell(), null, Path.GetTempPath(), _ => true);
                programs.Attach(libNet.Session);
                programs.Rows[5].AvailableText = string.Format(Format.PtBr, Strings.Programs_Available, "v2.4.0", "6 MB");
                Show("programas", new ProgramsView { DataContext = programs });

                var themes = new ThemesViewModel(new NoShell(), new SampleThemes(), Path.GetTempPath(), (_, _) => true);
                themes.OpenedAsync().GetAwaiter().GetResult();
                themes.Previews.GetAwaiter().GetResult();
                themes.Rows[0].Status = string.Format(Format.PtBr, Strings.Themes_Queued, themes.Rows[0].Name);
                Show("temas", new ThemesView { DataContext = themes });

                var savesNet = new FakeNetwork();
                savesNet.Web.Dirs = new()
                {
                    ["/dev_hdd0/home"] = [new("00000001", null, true)],
                    ["/dev_hdd0/home/00000001/savedata"] = [new("BLUS12345-SAVE00", null, true, new DateTime(2026, 12, 10, 22, 15, 0)), new("NPUB12345-AUTO", null, true, new DateTime(2026, 11, 3, 9, 0, 0))],
                };
                savesNet.Web.Page = url => url.Contains("BLUS") ? "<table><tr><td align=top>ATTRIBUTE<td>00000001</tr><tr><td align=top>SUB_TITLE<td>Fase 3</tr><tr><td align=top>TITLE<td>Jogo de Exemplo</tr></table>" : "<table><tr><td align=top>TITLE<td>Outro Jogo</tr></table>";
                var saves = new SavesViewModel(dialogs, new NoShell(), null, Path.GetTempPath(), () => false);
                saves.Attach(savesNet.Session);
                saves.LoadAsync().GetAwaiter().GetResult();
                Show("saves", new SavesView { DataContext = saves });

                var tools = new ToolsViewModel(dialogs);
                var sample = Path.Combine(Path.GetTempPath(), "ps3kit-views-" + Guid.NewGuid().ToString("N") + ".txt");
                File.WriteAllText(sample, "nada");
                tools.Show(sample);
                File.Delete(sample);
                Show("ferramentas", new ToolsView { DataContext = tools });

                var summary = new SummaryViewModel(["Jogo de Exemplo"], [new FailedRow("Outro", "o PS3 parou de responder.")], [], ["Pacote Pequeno"]);
                Show("resumo", new SummaryView { DataContext = summary });
                headerOutside = MainWindowLoad.HeaderLinksOutside();
                // Other languages have words of other lengths: the header must fit in them too.
                Language.Apply(Language.English);
                try
                {
                    headerOutside.AddRange(MainWindowLoad.HeaderLinksOutside("janela-estreita-en.png"));
                    Language.Apply(Language.Spanish);
                    headerOutside.AddRange(MainWindowLoad.HeaderLinksOutside("janela-estreita-es.png"));
                }
                finally { Language.Apply(Language.Portuguese); }
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(failure is null, failure?.ToString());
        Assert.Empty(headerOutside);
        Assert.Equal(["conectar", "fila", "console", "biblioteca", "programas", "temas", "saves", "ferramentas", "resumo"], built);

        void Show(string name, UserControl view)
        {
            var host = new Border { Background = Brushes.White, Child = view, Width = 1000, Height = 900 };
            TextElement(host);
            host.Measure(new Size(1000, 900));
            host.Arrange(new Rect(0, 0, 1000, 900));
            host.UpdateLayout();
            Assert.True(view.ActualHeight > 0);
            built.Add(name);

            if (Environment.GetEnvironmentVariable("PS3KIT_SCREENS") is not { Length: > 0 } folder) return;
            Directory.CreateDirectory(folder);
            var bitmap = new RenderTargetBitmap(1000, 900, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(host);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }

        static void TextElement(Border host)
        {
            System.Windows.Documents.TextElement.SetFontFamily(host, new FontFamily("Segoe UI"));
            System.Windows.Documents.TextElement.SetFontSize(host, 14);
        }
    }
}
