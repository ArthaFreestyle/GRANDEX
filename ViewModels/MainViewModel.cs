using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

/// <summary>Berpindah antara layar masuk dan kasir.</summary>
public partial class MainViewModel : ObservableObject
{
    private readonly SesiKasir _sesi;
    private readonly MasukViewModel _masuk;
    private readonly KasirViewModel _kasir;
    private (long User, long Ruang)? _sesiTerakhir;

    [ObservableProperty]
    private string _title = "GRANDEX";

    [ObservableProperty]
    private ObservableObject _halaman;

    public MainViewModel(SesiKasir sesi, MasukViewModel masuk, KasirViewModel kasir)
    {
        _sesi = sesi;
        _masuk = masuk;
        _kasir = kasir;
        _halaman = masuk;

        masuk.Selesai += BukaKasir;
        kasir.MintaKeluar += KeluarAsync;
        sesi.Berakhir += () => Application.Current.Dispatcher.BeginInvoke(
            () => BukaMasuk("Sesi habis. Masuk lagi; isi keranjang masih tersimpan."));
    }

    private void BukaKasir()
    {
        // Keranjang dipertahankan hanya kalau orang dan ruangnya sama dengan sebelum sesi habis.
        var sesi = (_sesi.User!.Id, _sesi.Ruang!.Id);
        if (_sesiTerakhir != sesi) _kasir.Reset();
        _sesiTerakhir = sesi;
        _kasir.Riwayat.Tutup();
        _kasir.Pengaturan.Tutup();
        _kasir.Pelunasan.Tutup();
        _kasir.Parkir.Tutup();

        Halaman = _kasir;
    }

    private void BukaMasuk(string? pesan)
    {
        _masuk.Mulai(pesan);
        Halaman = _masuk;
    }

    private async void KeluarAsync()
    {
        BukaMasuk(null);
        await _sesi.KeluarAsync();
    }
}
