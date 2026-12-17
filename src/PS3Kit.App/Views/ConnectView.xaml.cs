using System.Windows.Controls;
using System.Windows.Data;

namespace PS3Kit.App.Views;

public partial class ConnectView : UserControl
{
    public ConnectView()
    {
        InitializeComponent();
    }

    private void OnFtpPassword(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.ConnectViewModel vm && sender is PasswordBox box) vm.FtpPassword = box.Password;
    }

    /// <summary>Double click on a PS3 of the list connects to it (Enter already does: the button is the default one).</summary>
    private void OnFoundDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is ViewModels.ConnectViewModel { SelectedFound: not null } vm && vm.ConnectCommand.CanExecute(null))
            vm.ConnectCommand.Execute(null);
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
