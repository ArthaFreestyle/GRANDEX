using System.Windows;
using System.Windows.Input;
using GRANDEX.ViewModels;

namespace GRANDEX.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    /// <summary>F11 berpindah antara layar penuh dan jendela biasa.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.F11 || e.IsRepeat) return;
        e.Handled = true;

        var penuh = WindowStyle != WindowStyle.None;
        // Harus lewat Normal dulu, kalau tidak taskbar tetap terlihat saat kembali ke layar penuh.
        WindowState = WindowState.Normal;
        WindowStyle = penuh ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        ResizeMode = penuh ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowState = WindowState.Maximized;
    }
}
