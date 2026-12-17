using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App.Views;

/// <summary>The queue: files and folders dropped anywhere on the screen go to <see cref="QueueViewModel.AddFilesAsync(IEnumerable{string})"/>.</summary>
public partial class QueueView : UserControl
{
    public QueueView()
    {
        InitializeComponent();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var ok = e.Data.GetDataPresent(DataFormats.FileDrop) && DataContext is QueueViewModel { IsRunning: false, IsReading: false };
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (DataContext is QueueViewModel vm && e.Data.GetData(DataFormats.FileDrop) is string[] paths) _ = vm.AddFilesAsync(paths);
        e.Handled = true;
    }

    private void OnShown(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock text) LiveRegion.Announce(text);
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
