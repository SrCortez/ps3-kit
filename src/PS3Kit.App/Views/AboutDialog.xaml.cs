using System.Windows;

namespace PS3Kit.App.Views;

/// <summary>Version, license and credits.</summary>
public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
