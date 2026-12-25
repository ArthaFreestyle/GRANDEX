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

    private Window? _jendela;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Didengar di jendela, bukan di layar ini: begitu panel ditutup atau tombol yang ditekan menjadi mati,
        // fokus jatuh ke jendela dan tombol pintas tidak akan lewat sini lagi.
        LepasTombolPintas();
        _jendela = Window.GetWindow(this);
        if (_jendela is not null) _jendela.PreviewKeyDown += OnTombolPintas;
        Kasir?.MuatCommand.Execute(null);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => LepasTombolPintas();

    private void LepasTombolPintas()
    {
        if (_jendela is not null) _jendela.PreviewKeyDown -= OnTombolPintas;
        _jendela = null;
    }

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
        if (Kasir is { ModeFokus: true, IsSukses: false, IsBonBayar: false, Riwayat.Terbuka: false, Pengaturan.Terbuka: false, Pelunasan.Terbuka: false, Parkir.Terbuka: false })
            KotakCari.Focus();
    });

    private void OnPerluFokus(object sender, RoutedEventArgs e) => FokusKeCari();

    private void OnCariLepasFokus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Selama tombol mouse ditekan, menarik fokus akan membatalkan klik; OnMouseUp yang mengurusnya.
        if (e.NewFocus is not null && Mouse.LeftButton == MouseButtonState.Released) FokusKeCari();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e) => FokusKeCari();

    // ---------- Tombol pintas ----------

    /// <summary>
    /// F2 cari, F3 riwayat, F4 bayar lalu selesai, F5 diskon nota, F6–F8 metode bayar, F9 pelunasan BON,
    /// F10 tahan keranjang (atau buka daftar yang ditahan kalau kosong), Esc kembali, Ctrl+P cetak struk, Ctrl+S invoice PDF.
    /// </summary>
    private void OnTombolPintas(object sender, KeyEventArgs e)
    {
        if (Kasir is not { } k) return;

        // Windows mengirim F10 sebagai tombol sistem. Kalau dibiarkan, jendela masuk mode menu
        // dan tombol berikutnya ikut tertelan.
        var tombol = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var tanpa = Keyboard.Modifiers == ModifierKeys.None;
        if (tombol == Key.F10 && tanpa) e.Handled = true;
        if (e.IsRepeat) return;

        // Panel yang terbuka menangani tombolnya sendiri; keranjang di belakangnya tidak boleh ikut berubah.
        // Esc diurus di sini supaya tetap menutup panel walaupun fokusnya sudah lepas dari panel itu.
        ICommand? tutup = k.Pengaturan.Terbuka ? k.Pengaturan.TutupCommand
            : k.Parkir.Terbuka ? k.Parkir.TutupCommand
            : k.Pelunasan.Terbuka ? k.Pelunasan.TutupCommand
            : k.Riwayat.Terbuka ? k.Riwayat.TutupCommand
            : null;
        if (tutup is not null)
        {
            if (tombol != Key.Escape || !tanpa) return;
            e.Handled = true;
            tutup.Execute(null);
            return;
        }

        ICommand? perintah = (tombol, tanpa, ctrl) switch
        {
            (Key.F3, true, _) => k.Riwayat.BukaCommand,
            (Key.F9, true, _) => k.Pelunasan.BukaCommand,
            (Key.F4, true, _) => k.IsJual ? k.BayarCommand : k.IsBayar ? k.SelesaiCommand : null,
            (Key.F5, true, _) => k.AturDiskonNotaCommand,
            (Key.F6, true, _) when k.IsBayar => k.PilihTunaiCommand,
            (Key.F7, true, _) when k.IsBayar => k.PilihQrisCommand,
            (Key.F8, true, _) when k.IsBayar => k.PilihBonCommand,
            (Key.F10, true, _) when !k.IsSukses => k.Kosong ? k.Parkir.BukaCommand : k.TahanCommand,
            (Key.Escape, true, _) => k.IsBayar ? k.BatalBayarCommand : k.IsSukses ? k.TransaksiBaruCommand : null,
            (Key.P, _, true) when k.IsSukses => k.CetakStrukCommand,
            (Key.S, _, true) when k.IsSukses => k.SimpanInvoiceCommand,
            _ => null,
        };

        if (e.Key == Key.F2 && tanpa && k.IsJual)
        {
            KotakCari.Focus();
            KotakCari.SelectAll();
            e.Handled = true;
            return;
        }
        if (perintah is null) return;
        e.Handled = true;
        if (!perintah.CanExecute(null)) return;
        perintah.Execute(null);

        if (e.Key == Key.F8) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => KotakPelanggan.Focus());
        else if (e.Key == Key.Escape) FokusKeCari();
    }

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
