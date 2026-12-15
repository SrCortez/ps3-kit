using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Views;

/// <summary>When the screen comes in for the first time it reads the catalogue of themes from the ThemeLab PS site.</summary>
public partial class ThemesView : UserControl
{
    public ThemesView() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ThemesViewModel vm) return;
        try { await vm.OpenedAsync(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogOnly(ex);   // the screen keeps what it had; "Atualizar a lista" tries again
        }
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
