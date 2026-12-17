using System.Windows.Controls;
using System.Windows.Data;

namespace PS3Kit.App.Views;

public partial class SummaryView : UserControl
{
    public SummaryView()
    {
        InitializeComponent();
    }

    private void OnShown(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is TextBlock text) LiveRegion.Announce(text);
    }

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
