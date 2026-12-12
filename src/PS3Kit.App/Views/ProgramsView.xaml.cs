using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Views;

/// <summary>When the screen comes in it reads from the PS3 (never from the internet) which of the programs are installed.</summary>
public partial class ProgramsView : UserControl
{
    public ProgramsView() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ProgramsViewModel vm) return;
        try { await vm.ReadInstalledAsync(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The rows keep saying "não sei dizer".
        }
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
