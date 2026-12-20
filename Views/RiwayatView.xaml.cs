using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GRANDEX.Views;

public partial class RiwayatView : UserControl
{
    public RiwayatView() => InitializeComponent();

    private void OnTampil(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        GulirDaftar.ScrollToTop();
        // Tanpa ini ketikan masih masuk ke keranjang yang tertutup di belakang.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => KotakCari.Focus());
    }
}
