using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Views;

/// <summary>Reads the saves of the PS3 when the screen comes in.</summary>
public partial class SavesView : UserControl
{
    public SavesView() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SavesViewModel vm) return;
        try { await vm.LoadAsync(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // "Ler de novo" is there.
        }
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
