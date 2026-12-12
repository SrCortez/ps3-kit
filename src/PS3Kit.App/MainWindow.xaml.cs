using System.ComponentModel;
using System.Windows;
using PS3Kit.App.ViewModels;

namespace PS3Kit.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>With the queue running, closing asks first (and stops the queue when the answer is Sim).</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is MainViewModel main && !main.ConfirmClose()) e.Cancel = true;
    }
}
