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

    protected override void OnStartup(StartupEventArgs e)
    {
        var demo = IsDemo(e.Args);
        // Before the first text is shown, even the "already open" notice.
        PS3Kit.App.Language.Apply(PS3Kit.App.Language.FromArgs(e.Args) ?? new AppConfig(AppPaths.Config).LoadLanguage());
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
        var dataDir = demo ? Path.Combine(Path.GetTempPath(), "PS3Kit-demo") : AppPaths.DataDir;
        var registry = new SentRegistry(demo ? Path.Combine(dataDir, "enviados.json") : AppPaths.SentRegistry);
        var config = new AppConfig(demo ? Path.Combine(dataDir, "config.json") : AppPaths.Config);
        // WebManClient applies its own timeout to each call; the HttpClient must not cut a long refresh short.
        IPs3Network network = demo ? new DemoNetwork() : new Ps3Network(
            // The console's pages are a few KB; whatever answers at that address with far more than that is not read whole.
            new HttpClient { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 16 * 1024 * 1024 }, config.LoadFtpLogin);
        var dialogs = new DialogService { SaveLanguage = config.SaveLanguage };
        // The taskbar button belongs to the main window, which does not exist yet: it is looked up when the queue reports.
        var taskbar = new TaskbarProgress(() => MainWindow?.TaskbarItemInfo);

        var journal = new PS3Kit.Core.Queue.QueueJournal(Path.Combine(dataDir, "fila.json"));
        var queue = new QueueViewModel(network, registry, dialogs, taskbar, journal: journal);
        if (demo) queue.AddItems(DemoNetwork.SampleItems());
        // The demo never touches the internet: no version check there.
        IReleaseCheck? releases = demo ? null : new GitHubReleaseCheck(new HttpClient());
        var console = new ConsoleViewModel(dialogs, new ShellService(), config, () => queue.IsRunning, releases);
        var main = new MainViewModel(new ConnectViewModel(network, config, dialogs), queue, dialogs, console,
            new LibraryViewModel(dialogs, registry, () => queue.IsRunning,
                demo ? null : session => { var login = config.LoadFtpLogin(); return new PS3Kit.Core.Transfer.FluentFtpOps(session.Ip, user: login?.User, password: login?.Password); }),
            // The demo never touches the internet: no source there, only "já baixei" and the author's page.
            new ProgramsViewModel(dialogs, new ShellService(), demo ? null : new PS3Kit.Core.Programs.GitHubProgramSource(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }),
                Path.Combine(dataDir, "programas"), files => queue.AddFiles(files)),
            new SavesViewModel(dialogs, new ShellService(),
                demo ? null : session => { var login = config.LoadFtpLogin(); return new PS3Kit.Core.Transfer.FluentFtpOps(session.Ip, user: login?.User, password: login?.Password); },
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS3 Kit", "Saves"), () => queue.IsRunning),
            new ToolsViewModel(dialogs));

        var window = new MainWindow { DataContext = main };
        if (demo) window.Title = Strings.App_Title + " — " + Strings.App_DemoSuffix;
        MainWindow = window;
        // The queue ended while the person was elsewhere: the taskbar button blinks until they come back.
        queue.Finished += _ => PS3Kit.App.Services.WindowAttention.Ask(window);
        window.Show();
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
