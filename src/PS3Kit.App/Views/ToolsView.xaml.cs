using System.Windows.Controls;
using System.Windows.Data;

namespace PS3Kit.App.Views;

public partial class ToolsView : UserControl
{
    public ToolsView() => InitializeComponent();

    private void OnSpoken(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is TextBlock text) LiveRegion.Announce(text);
    }
}
