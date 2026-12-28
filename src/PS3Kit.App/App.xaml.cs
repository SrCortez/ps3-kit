using System.Windows;
using System.Windows.Threading;
using PS3Kit.App.Demo;
using PS3Kit.App.Errors;
using PS3Kit.App.Progress;
using PS3Kit.App.Services;
using PS3Kit.App.ViewModels;
using PS3Kit.Core.Items;

namespace PS3Kit.App;

public partial class App : Application
{
    // One instance only: two windows would share the record of what was sent and could send the same file twice.
    private static Mutex? _singleInstance;

    /// <summary>Runs the screens against a PS3 that exists only inside the program (no network): <c>PS3Kit.App.exe --demo</c>.</summary>
    internal const string DemoSwitch = "--demo";

    internal static bool IsDemo(IReadOnlyList<string> args) =>
        args.Any(a => string.Equals(a, DemoSwitch, StringComparison.OrdinalIgnoreCase));

    /// <summary>For rehearsing a catalogue before it is published: another address, https or this computer only.</summary>
    internal const string ThemeCatalogVariable = "PS3KIT_CATALOGO_TEMAS";

    /// <summary>The address in the variable, or null (the public catalogue) when it is empty or not an allowed address.</summary>
    internal static Uri? ThemeCatalogOverride(string? value) =>
        !string.IsNullOrWhiteSpace(value) && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var u) && PS3Kit.Core.Themes.ThemeCatalog.Allowed(u) ? u : null;

    protected override void OnStartup(StartupEventArgs e)
    {
        var demo = IsDemo(e.Args);
        // Before the first text is shown, even the "already open" notice.
        PS3Kit.App.Language.Apply(PS3Kit.App.Language.FromArgs(e.Args)
            ?? (demo ? new AppConfig(Path.Combine(DemoFiles.Folder, "config.json")).LoadLanguage() : null) ?? new AppConfig(AppPaths.Config).LoadLanguage());
        if (demo) DemoFiles.Prepare(DemoFiles.Folder);
        if (!demo)
        {
            _singleInstance = new Mutex(initiallyOwned: true, @"Local\PS3Kit.SingleInstance", out bool createdNew);
            if (!createdNew)
            {
                DialogService.ShowPlain(Strings.App_AlreadyRunning);
                Shutdown();
                return;
            }
        }

        base.OnStartup(e);
        // Light colours, or the Windows High Contrast ones, and follow Windows changing it while the program runs.
        Themes.ThemeManager.Attach(this);
        Views.AccessKeyGuard.Register();
        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            // A plain box with no owner: this runs on whatever thread failed, where no window of ours may be touched.
            if (args.ExceptionObject is Exception ex)
                ReportFatal(ex, text => MessageBox.Show(text, Strings.App_Title, MessageBoxButton.OK, MessageBoxImage.Error));
        };

        // The demo keeps its own files apart, so it never touches the real record of what was sent.
        var dataDir = demo ? DemoFiles.Folder : AppPaths.DataDir;
        var registry = new SentRegistry(demo ? Path.Combine(dataDir, "enviados.json") : AppPaths.SentRegistry);
        var config = new AppConfig(demo ? Path.Combine(dataDir, "config.json") : AppPaths.Config);
        // WebManClient applies its own timeout to each call; the HttpClient must not cut a long refresh short.
        var real = demo ? null : new Ps3Network(
            // The console's pages are a few KB; whatever answers at that address with far more than that is not read whole.
            local => new HttpClient(local is null ? new SocketsHttpHandler() : PS3Kit.Core.Connect.BoundHttp.Handler(local))
                { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 16 * 1024 * 1024 },
            config.LoadFtpLogin, () => config.NetworkCard);
        IPs3Network network = real is null ? new DemoNetwork() : real;
        // The demo never touches the internet: no version check there.
        var update = new UpdateViewModel(demo ? null : new GitHubOwnReleaseCheck(new HttpClient { MaxResponseContentBufferSize = 4 * 1024 * 1024 }), new ShellService(), config, AppInfo.Version);
        var dialogs = new DialogService { SaveLanguage = config.SaveLanguage, Update = update };
        // The taskbar button belongs to the main window, which does not exist yet: it is looked up when the queue reports.
        var taskbar = new TaskbarProgress(() => MainWindow?.TaskbarItemInfo);

        var journal = new PS3Kit.Core.Queue.QueueJournal(Path.Combine(dataDir, "fila.json"));
        var queue = new QueueViewModel(network, registry, dialogs, taskbar, journal: journal);
        if (demo) queue.AddItems(DemoNetwork.SampleItems());
        IReleaseCheck? releases = demo ? null : new GitHubReleaseCheck(new HttpClient());
        var console = new ConsoleViewModel(dialogs, new ShellService(), config, () => queue.IsRunning, releases);
        var themeCatalog = ThemeCatalogOverride(Environment.GetEnvironmentVariable(ThemeCatalogVariable));
        var connect = new ConnectViewModel(network, config, dialogs);
        var main = new MainViewModel(connect, queue, dialogs, console,
            new LibraryViewModel(dialogs, registry, () => queue.IsRunning,
                real is null ? null : session => real.OpenFtp(session.Ip)),
            // The demo never touches the internet: no source there, only "já baixei" and the author's page.
            new ProgramsViewModel(dialogs, new ShellService(), demo ? null : new PS3Kit.Core.Programs.GitHubProgramSource(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }),
                Path.Combine(dataDir, "programas"), files => queue.AddFiles(files)),
            new SavesViewModel(dialogs, new ShellService(),
                real is null ? null : session => real.OpenFtp(session.Ip),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS3 Kit", "Saves"), () => queue.IsRunning),
            new ToolsViewModel(dialogs),
            // The demo never touches the internet: no catalogue there, unless a rehearsal address was given on purpose.
            // A redirect is never followed: the files must come from the catalogue's own site.
            new ThemesViewModel(new ShellService(), demo && themeCatalog is null ? null : new PS3Kit.Core.Themes.ThemeLabSource(
                    new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan }, themeCatalog),
                Path.Combine(dataDir, "temas"), (file, name) => queue.AddFiles([file], new Dictionary<string, string> { [file] = name }), LogOnly), update);

        var window = new MainWindow { DataContext = main };
        if (demo) window.Title = Strings.App_Title + " — " + Strings.App_DemoSuffix;
        MainWindow = window;
        // The queue ended while the person was elsewhere: the taskbar button blinks until they come back.
        // ... and a notice beside the clock says how it went. The icon there also brings the window back with a click.
        var tray = new TrayIcon(window, window.Title);
        queue.Finished += summary =>
        {
            tray.Notify(Strings.Tray_QueueDoneTitle, summary.Short);
            PS3Kit.App.Services.WindowAttention.Ask(window);
        };
        // A cable plugged in or a VPN turned on changes the list of cards and the direct cable tip.
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (_, _) => Dispatcher.BeginInvoke(connect.RefreshCards);
        window.Show();
        _ = update.CheckAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstance is not null)
        {
            try { _singleInstance.ReleaseMutex(); } catch (ApplicationException) { }
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ShowUnexpected(e.Exception);
        e.Handled = true;
    }

    /// <summary>A background task failed and nobody awaited it: same friendly message, shown on the UI thread.</summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var error = e.Exception.InnerExceptions.Count == 1 ? e.Exception.InnerExceptions[0] : e.Exception;
        LogOnly(error);
        e.SetObserved();
        Dispatcher.BeginInvoke(() => ShowUnexpected(error));
    }

    /// <summary>Records the error and shows the one error window; never throws, whatever goes wrong while showing.</summary>
    internal static void ShowUnexpected(Exception error)
    {
        try
        {
            var info = ErrorText.For(error, Strings.Error_Unexpected);
            ErrorLog.Default.Write(info, error);
            new DialogService().ShowError(info);
        }
        catch (Exception)
        {
            // The error window itself failed: the plain box is the last resort, and it must not throw either.
            try { DialogService.ShowPlain(Strings.Error_Unexpected + Environment.NewLine + Environment.NewLine + Strings.Error_DoUnknown, isError: true); }
            catch (Exception) { }
        }
    }

    /// <summary>A failure outside the screen thread that Windows is about to end the program for: the record first, then one plain sentence.</summary>
    internal static void ReportFatal(Exception error, Action<string> show)
    {
        LogOnly(error);
        try { show(Strings.Error_Fatal); }
        catch (Exception) { }
    }

    /// <summary>Log only, never throws.</summary>
    internal static void LogOnly(Exception error)
    {
        try { ErrorLog.Default.Write(ErrorText.For(error, Strings.Error_Unexpected), error); }
        catch (Exception) { }
    }
}
