using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GRANDEX.Views;

public partial class ParkirView : UserControl
{
    public ParkirView() => InitializeComponent();

    private void OnTampil(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Tanpa ini hasil scan masih masuk ke keranjang yang tertutup di belakang.
        if (e.NewValue is true) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus());
    }
}
