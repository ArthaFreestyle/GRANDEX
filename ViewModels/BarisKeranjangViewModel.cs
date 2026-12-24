using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Models;

namespace GRANDEX.ViewModels;

/// <summary>Satu baris keranjang: barang, satuan, dan jumlahnya.</summary>
public partial class BarisKeranjangViewModel : ObservableObject
{
    private readonly KasirViewModel _kasir;
    private int _jumlah = 1;
    private string _jumlahTeks = "1";

    public BarisKeranjangViewModel(KasirViewModel kasir, Produk produk)
    {
        _kasir = kasir;
        Produk = produk;
        Satuan = produk.Satuan[0];
        PilihanSatuan = SusunPilihan();
    }

    /// <summary>Pakai harga dan satuan terbaru dari server; jumlahnya tidak berubah.</summary>
    internal void Perbarui(Produk produk)
    {
        // Satuan yang tidak dijual lagi dibiarkan apa adanya; server yang akan menolaknya saat disimpan.
        if (produk.Satuan.FirstOrDefault(s => s.Id == Satuan.Id) is not { } satuan) return;
        Produk = produk;
        Satuan = satuan;
        PilihanSatuan = SusunPilihan();
    }

    private IReadOnlyList<PilihanSatuanViewModel> SusunPilihan() =>
        [.. Produk.Satuan.Select(s => new PilihanSatuanViewModel(_kasir, this, s))];

    public Produk Produk { get; private set; }
    public SatuanProduk Satuan { get; internal set; }
    public IReadOnlyList<PilihanSatuanViewModel> PilihanSatuan { get; private set; }

    public int Jumlah
    {
        get => _jumlah;
        internal set
        {
            _jumlah = value;
            _jumlahTeks = value.ToString();
        }
    }

    /// <summary>Isi kolom jumlah. Boleh kosong sementara kasir masih mengetik.</summary>
    public string JumlahTeks
    {
        get => _jumlahTeks;
        set
        {
            if (_kasir.Terkunci)
            {
                OnPropertyChanged();
                return;
            }
            var angka = new string([.. value.Where(c => c is >= '0' and <= '9').Take(4)]);
            _jumlahTeks = angka;
            if (angka.Length > 0)
                _kasir.AturJumlah(this, Math.Max(1, int.Parse(angka)));
            OnPropertyChanged();
        }
    }

    /// <summary>Harga yang diketik kasir lewat keypad; null berarti ikut daftar harga.</summary>
    internal decimal? HargaManual { get; set; }

    /// <summary>Diskon baris dalam persen, 0–100.</summary>
    internal decimal DiskonPersen { get; set; }

    public decimal HargaSatuan => HargaManual ?? Satuan.HargaJual;
    public bool HargaDiubah => HargaSatuan != Satuan.HargaJual;
    public decimal Diskon => Math.Round(Jumlah * HargaSatuan * DiskonPersen / 100, MidpointRounding.AwayFromZero);

    public string Nama => Produk.Nama;
    public string NamaSatuan => Satuan.Nama;
    public string LabelJumlah => "Jumlah " + Nama;
    public string HargaLabel =>
        $"{Format.Rupiah(HargaSatuan)} / {Satuan.Nama}"
        + (HargaDiubah ? $" (daftar {Format.Rupiah(Satuan.HargaJual)})" : "")
        + (DiskonPersen > 0 ? $" · diskon {Format.Angka(DiskonPersen)}%" : "");
    public decimal Subtotal => Jumlah * HargaSatuan - Diskon;
    public string SubtotalLabel => Format.Rupiah(Subtotal);
    public bool Terpilih => _kasir.BarisTerpilih == this;
    public bool TampilSatuan => Terpilih && PilihanSatuan.Count > 1;
    public bool BisaTambah => Jumlah < _kasir.JumlahMaks(this, Satuan);
    public bool BatasTercapai => !BisaTambah;
    public string BatasLabel =>
        $"Sisa stok hanya {Format.Angka(_kasir.JumlahMaks(this, Satuan))} {Satuan.Nama}";

    [RelayCommand]
    private void Pilih() => _kasir.PilihBaris(this);

    [RelayCommand]
    private void Tambah()
    {
        _kasir.PilihBaris(this);
        _kasir.AturJumlah(this, Jumlah + 1);
    }

    [RelayCommand]
    private void Kurangi()
    {
        _kasir.PilihBaris(this);
        _kasir.AturJumlah(this, Jumlah - 1);
    }

    [RelayCommand]
    private void Hapus() => _kasir.HapusBaris(this);

    /// <summary>Kembalikan kolom yang ditinggal kosong ke jumlah terakhir.</summary>
    public void RapikanJumlah()
    {
        _jumlahTeks = Jumlah.ToString();
        OnPropertyChanged(nameof(JumlahTeks));
    }

    internal void Segarkan()
    {
        OnPropertyChanged(string.Empty);
        foreach (var pilihan in PilihanSatuan) pilihan.Segarkan();
    }
}

/// <summary>Chip satuan di baris keranjang yang sedang dipilih.</summary>
public partial class PilihanSatuanViewModel(
    KasirViewModel kasir, BarisKeranjangViewModel baris, SatuanProduk satuan) : ObservableObject
{
    public string Label => $"{satuan.Nama} · {Format.Rupiah(satuan.HargaJual)}";
    public bool Terpilih => baris.Satuan == satuan;

    [RelayCommand]
    private void Pilih() => kasir.AturSatuan(baris, satuan);

    internal void Segarkan() => OnPropertyChanged(string.Empty);
}
