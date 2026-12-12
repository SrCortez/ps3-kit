using System.Windows;

namespace PS3Kit.App.Views;

/// <summary>The "Dúvidas frequentes" page.</summary>
public partial class FaqDialog : Window
{
    public FaqDialog()
    {
        InitializeComponent();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
