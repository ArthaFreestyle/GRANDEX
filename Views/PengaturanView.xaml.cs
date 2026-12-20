using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GRANDEX.Views;

public partial class PengaturanView : UserControl
{
    public PengaturanView() => InitializeComponent();

    private void OnTampil(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Fokus ke layar ini sendiri, bukan ke isian, supaya hasil scan tidak masuk ke kolom tarif atau keranjang.
        if (e.NewValue is true) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus());
    }
}
