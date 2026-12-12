using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Views;

/// <summary>The screen keeps the time: it reads the PS3 every few seconds while it is on screen, and stops when it leaves.</summary>
public partial class ConsoleView : UserControl
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(5);
    private readonly DispatcherTimer _timer = new() { Interval = Every };

    public ConsoleView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Refresh();
        if (DataContext is ConsoleViewModel vm) _ = Safe(vm.CheckVersionAsync());
        _timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _timer.Stop();

    private void OnCheckVersion(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && DataContext is ConsoleViewModel vm) _ = Safe(vm.CheckVersionAsync());
    }

    private void Refresh()
    {
        if (DataContext is ConsoleViewModel vm) _ = Safe(vm.RefreshAsync());
    }

    /// <summary>A reading that fails in an unforeseen way must not take the program down: the next tick tries again.</summary>
    private static async Task Safe(Task work)
    {
        try { await work; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Nothing to show: the screen already says when the PS3 does not answer, and the next tick reads again.
        }
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
