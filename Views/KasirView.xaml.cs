using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GRANDEX.ViewModels;

namespace GRANDEX.Views;

public partial class KasirView : UserControl
{
    private const double LebarDesain = 1194;
    private const double TinggiDesain = 820;
    private const double SkalaMaks = 2;

    public KasirView() => InitializeComponent();

    private KasirViewModel? Kasir => DataContext as KasirViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => Kasir?.MuatCommand.Execute(null);

    /// <summary>Seluruh tampilan mengikuti ukuran layar, jadi tombol tetap besar dan terjangkau dua tangan di layar mana pun.</summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var skala = Math.Min(SkalaMaks, Math.Min(e.NewSize.Width / LebarDesain, e.NewSize.Height / TinggiDesain));
        Isi.LayoutTransform = new ScaleTransform(skala, skala);
    }

    // CornerRadius tidak memotong isi, jadi sudut daftar keranjang dibulatkan lewat Clip.
    private void OnKeranjangSizeChanged(object sender, SizeChangedEventArgs e) =>
        ((UIElement)sender).Clip = new RectangleGeometry(new Rect(e.NewSize), 16, 16);

    // ---------- Mode fokus scanner: kursor selalu kembali ke kolom cari ----------

    private void FokusKeCari() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        // Saat memilih pelanggan BON, kasir mengetik di kolom cari pelanggan, jadi fokusnya jangan direbut.
        if (Kasir is { ModeFokus: true, IsSukses: false, IsBonBayar: false, Riwayat.Terbuka: false, Pengaturan.Terbuka: false })
            KotakCari.Focus();
    });

    private void OnPerluFokus(object sender, RoutedEventArgs e) => FokusKeCari();

    private void OnCariLepasFokus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Selama tombol mouse ditekan, menarik fokus akan membatalkan klik; OnMouseUp yang mengurusnya.
        if (e.NewFocus is not null && Mouse.LeftButton == MouseButtonState.Released) FokusKeCari();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e) => FokusKeCari();

    // ---------- Kolom jumlah ----------

    private void OnJumlahMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Klik pertama memilih seluruh angka supaya ketikan langsung menimpa.
        var kotak = (TextBox)sender;
        if (kotak.IsKeyboardFocusWithin) return;
        kotak.Focus();
        e.Handled = true;
    }

    private void OnJumlahFokus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var kotak = (TextBox)sender;
        (kotak.DataContext as BarisKeranjangViewModel)?.PilihCommand.Execute(null);
        kotak.SelectAll();
    }

    private void OnJumlahLepasFokus(object sender, KeyboardFocusChangedEventArgs e) =>
        (((TextBox)sender).DataContext as BarisKeranjangViewModel)?.RapikanJumlah();

    private void OnLapisanTampil(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false) FokusKeCari();
    }

    private void OnSuksesTampil(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => TombolCetak.Focus());
    }
}
