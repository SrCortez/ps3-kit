using System.Windows;
using Microsoft.Win32;
using PS3Kit.App.Errors;
using PS3Kit.App.ViewModels;
using PS3Kit.App.Views;

namespace PS3Kit.App.Services;

/// <summary>Real Windows dialogs.</summary>
public sealed class DialogService : IDialogService
{
    private static Window? Owner => Application.Current is { } app ? OwnerAmong(app.Windows.OfType<Window>().ToList(), app.MainWindow) : null;

    /// <summary>
    /// The window a new dialog belongs to: the active one; with the program in the background (no window is active), the
    /// dialog opened last — it is modal, so the new one must sit over it, not over the main window behind it.
    /// </summary>
    internal static Window? OwnerAmong(IReadOnlyList<Window> windows, Window? main) =>
        windows.FirstOrDefault(w => w.IsActive)
        ?? windows.LastOrDefault(w => w.IsVisible && !ReferenceEquals(w, main))
        ?? main;

    /// <summary>
    /// The only place with a Windows message box: Yes/No questions and plain notices, all titled from the resource.
    /// </summary>
    private static MessageBoxResult Box(string text, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var owner = Owner;
        return owner is null
            ? MessageBox.Show(text, Strings.App_Title, buttons, icon, defaultResult)
            : MessageBox.Show(owner, text, Strings.App_Title, buttons, icon, defaultResult);
    }

    /// <summary>A plain notice with no window of ours: for the moments before the main window exists, or when the error window itself failed.</summary>
    public static void ShowPlain(string text, bool isError = false) =>
        Box(text, MessageBoxButton.OK, isError ? MessageBoxImage.Error : MessageBoxImage.Information);

    public bool Confirm(string message) =>
        Box(message, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public int? Choose(string message, IReadOnlyList<string> options)
    {
        var list = new System.Windows.Controls.ListBox { ItemsSource = options, SelectedIndex = -1, Margin = new Thickness(0, 12, 0, 12) };
        System.Windows.Automation.AutomationProperties.SetName(list, message);
        var ok = new System.Windows.Controls.Button { Content = Strings.Choose_Ok, IsDefault = true, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
        var cancel = new System.Windows.Controls.Button { Content = Strings.Choose_Cancel, IsCancel = true, MinWidth = 96 };
        if (Application.Current.TryFindResource("PrimaryButton") is Style primary) ok.Style = primary;
        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(list);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = Strings.App_Title, Content = panel, Owner = Owner, Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedIndex >= 0;
        list.MouseDoubleClick += (_, _) => { if (list.SelectedIndex >= 0) window.DialogResult = true; };
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true && list.SelectedIndex >= 0 ? list.SelectedIndex : null;
    }

    public string? AskText(string message, string initial, int maxLength)
    {
        var box = new System.Windows.Controls.TextBox { Text = initial, MaxLength = maxLength, Margin = new Thickness(0, 12, 0, 12) };
        System.Windows.Automation.AutomationProperties.SetName(box, message);
        var ok = new System.Windows.Controls.Button { Content = Strings.Choose_Ok, IsDefault = true, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new System.Windows.Controls.Button { Content = Strings.Choose_Cancel, IsCancel = true, MinWidth = 96 };
        if (Application.Current.TryFindResource("PrimaryButton") is Style primary) ok.Style = primary;
        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = Strings.App_Title, Content = panel, Owner = Owner, Width = 460, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        ok.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true ? box.Text : null;
    }

    public void ShowError(ErrorInfo info) =>
        new ErrorDialog { DataContext = new ErrorViewModel(info, ErrorLog.Default.Folder, new ShellService(), Clipboard.SetText), Owner = Owner }.ShowDialog();

    public IReadOnlyList<string> PickFiles(string? title = null)
    {
        var dialog = new OpenFileDialog { Title = title ?? Strings.Dialog_FilesTitle, Filter = Strings.Dialog_FilesFilter, Multiselect = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileNames : [];
    }

    public string? PickFolder(string? title = null)
    {
        var dialog = new OpenFolderDialog { Title = title ?? Strings.Dialog_FolderTitle, Multiselect = false };
        return dialog.ShowDialog(Owner) == true ? dialog.FolderName : null;
    }

    public string? PickSaveZip(string folder)
    {
        var dialog = new OpenFileDialog { Title = Strings.Saves_PickTitle, Filter = Strings.Saves_PickFilter, Multiselect = false };
        if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public void ShowFaq() =>
        new FaqDialog { DataContext = new FaqViewModel(FaqViewModel.ReadEmbedded()), Owner = Owner }.ShowDialog();

    public void ShowAbout() =>
        new AboutDialog { DataContext = new AboutViewModel(ShowLicenses, SaveLanguage, Update), Owner = Owner }.ShowDialog();

    /// <summary>Keeps the language chosen in the About window; null where there is nowhere to keep it.</summary>
    public Action<string>? SaveLanguage { get; init; }

    /// <summary>The choice of being told of new versions, shown in the About window.</summary>
    public UpdateViewModel? Update { get; init; }

    private static void ShowLicenses() =>
        new LicensesDialog { DataContext = new LicensesViewModel(AppInfo.LicensesText(), Clipboard.SetText), Owner = Owner }.ShowDialog();
}
