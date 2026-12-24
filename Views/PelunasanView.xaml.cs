using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GRANDEX.Views;

public partial class PelunasanView : UserControl
{
    public PelunasanView() => InitializeComponent();

    private void OnTampil(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        GulirPelanggan.ScrollToTop();
        // Tanpa ini ketikan masih masuk ke keranjang yang tertutup di belakang.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => KotakCari.Focus());
    }
}
