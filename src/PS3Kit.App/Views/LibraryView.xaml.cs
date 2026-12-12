using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Views;

/// <summary>Reads the PS3 when the screen comes in, and stops the reading of names and sizes when it leaves.</summary>
public partial class LibraryView : UserControl
{
    public LibraryView() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is LibraryViewModel vm) _ = Safe(vm.LoadAsync());
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is LibraryViewModel vm) vm.Leave();
    }

    /// <summary>A reading that fails in an unforeseen way must not take the program down: "Ler de novo" is there.</summary>
    private static async Task Safe(Task work)
    {
        try { await work; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // The screen already says when the PS3 does not answer.
        }
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
