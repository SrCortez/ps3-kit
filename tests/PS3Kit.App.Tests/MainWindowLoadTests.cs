using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Tests;

/// <summary>
/// The header has eight links: in the narrowest window the program allows, none may be cut off. Runs inside the thread of
/// <see cref="ViewsLoadTests"/>, because a process can only have one WPF application.
/// </summary>
internal static class MainWindowLoad
{
    public static List<string> HeaderLinksOutside(string picture = "janela-estreita.png")
    {
        var outside = new List<string>();
        var dir = Path.Combine(Path.GetTempPath(), "ps3kit-main-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dialogs = new FakeDialogs();
        var net = new FakeNetwork();
        var config = new AppConfig(Path.Combine(dir, "config.json"), b => b, b => b);
        var queue = new QueueViewModel(net, new PS3Kit.Core.Items.SentRegistry(Path.Combine(dir, "enviados.json")), dialogs, new NoTaskbar(), new AwakeCounter().Start);
        // With the "newer version" strip open: it must fit in the narrowest window too.
        var update = new UpdateViewModel(new NewerRelease(), new PS3Kit.App.Services.ShellService(), config, "0.1.0");
        update.CheckAsync().GetAwaiter().GetResult();
        var main = new MainViewModel(new ConnectViewModel(net, config, dialogs), queue, dialogs, update: update);
        var window = new MainWindow { DataContext = main };
        var root = (FrameworkElement)window.Content;
        var size = new Size(window.MinWidth - 16, window.MinHeight - 40);   // the client area of the narrowest window
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();

        var links = 0;
        foreach (var button in Descendants(root).OfType<System.Windows.Controls.Button>())
        {
            links++;
            var box = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
            if (box.Left < 0 || box.Right > size.Width + 0.5 || box.Width < 1) outside.Add($"{button.Content}: {box.Left:0}..{box.Right:0} de {size.Width:0}");
        }
        if (links < 8) outside.Add($"só {links} botões encontrados na janela");
        if (Environment.GetEnvironmentVariable("PS3KIT_SCREENS") is { Length: > 0 } folder)
        {
            var bmp = new RenderTargetBitmap((int)size.Width, 140, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(folder, picture));
            png.Save(file);
        }
        window.Close();
        Directory.Delete(dir, true);
        return outside;
    }

    private sealed class NewerRelease : PS3Kit.App.Services.IOwnReleaseCheck
    {
        public Task<PS3Kit.App.Services.OwnRelease?> LatestAsync(CancellationToken ct) =>
            Task.FromResult<PS3Kit.App.Services.OwnRelease?>(new(PS3Kit.Core.WebMan.WebManVersion.Find("10.20.30")!, PS3Kit.App.Services.GitHubOwnReleaseCheck.ReleasesPage));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
