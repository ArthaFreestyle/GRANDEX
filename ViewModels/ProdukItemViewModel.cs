using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Models;

namespace GRANDEX.ViewModels;

/// <summary>Satu baris di daftar barang.</summary>
public partial class ProdukItemViewModel(KasirViewModel kasir, Produk produk) : ObservableObject
{
    public Produk Produk { get; internal set; } = produk;
    public string Nama => Produk.Nama;
    public string HargaLabel => Produk.Satuan is [var satuan, ..]
        ? $"{Format.Rupiah(satuan.HargaJual)} / {satuan.Nama}"
        : "Belum ada harga";
    public bool Tersedia => kasir.Tersedia(Produk);

    [RelayCommand]
    private void Tambah() => kasir.TambahProduk(Produk);

    internal void Segarkan() => OnPropertyChanged(string.Empty);
}
