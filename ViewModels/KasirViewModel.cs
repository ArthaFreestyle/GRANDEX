using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;
using Microsoft.Extensions.Logging;

namespace GRANDEX.ViewModels;

public enum TahapKasir { Jual, Bayar, Sukses }

public record UangCepat(string Label, decimal Nilai);

/// <summary>Bon: barang dibawa sekarang, dicatat sebagai piutang pelanggan (nota KREDIT), dibayar belakangan.</summary>
public enum MetodeBayar { Tunai, Qris, Bon }

public record PilihanPelanggan(Pelanggan Pelanggan, bool Terpilih)
{
    public string Label => Pelanggan.Kode is { Length: > 0 } kode ? $"{Pelanggan.Nama} · {kode}" : Pelanggan.Nama;
}

/// <summary>Apa yang diubah oleh angka di keypad saat menyusun keranjang.</summary>
/// <remarks>Tiga yang pertama untuk baris terpilih; DiskonNota untuk seluruh nota, dalam rupiah.</remarks>
public enum ModePad { Jumlah, Diskon, Harga, DiskonNota }

/// <param name="Kode">Angka, "C", "Del", atau nama <see cref="ModePad"/>.</param>
public record TombolPad(string Kode, string Label, bool IsMode = false, bool Terpilih = false);

public partial class KasirViewModel : ObservableObject
{
    /// <summary>Selama keranjang kosong, stok diambil ulang paling lama setiap selang ini.</summary>
    private static readonly TimeSpan SelangLatar = TimeSpan.FromSeconds(60);

    private readonly IProdukApi _produkApi;
    private readonly IPenjualanApi _penjualanApi;
    private readonly IPelangganApi _pelangganApi;
    private readonly SesiKasir _sesi;
    private readonly PengaturanKasir _pengaturan;
    private readonly IPrinterStruk _printer;
    private readonly IInvoicePdf _invoice;
    private readonly ILogger? _log;
    private readonly DispatcherTimer _timerPesan;
    private IReadOnlyList<ProdukItemViewModel> _semuaProduk = [];
    private DateTime _katalogDimuat;
    private readonly DispatcherTimer _timerLatar;
    private readonly StatusKoneksi _koneksi;
    private readonly DispatcherTimer _timerKoneksi;

    /// <summary>Koneksi sempat putus, jadi stok di layar perlu diambil ulang begitu tersambung.</summary>
    private volatile bool _stokTertinggal;

    /// <summary>Kapan stok di layar terakhir benar-benar diterima dari server.</summary>
    private DateTimeOffset? _stokPer;

    /// <summary>Hanya jawaban permintaan katalog terakhir yang dipakai; yang lebih lama bisa berisi stok sebelum nota terakhir.</summary>
    private int _versiKatalog;
    private bool _mengecekStok;

    /// <summary>Stok per produk dalam satuan dasar, belum dikurangi isi keranjang.</summary>
    private readonly Dictionary<long, long> _stok = [];

    private TahapKasir _tahap = TahapKasir.Jual;
    private ModePad _mode = ModePad.Jumlah;
    private MetodeBayar _metode;
    private Pelanggan? _pelanggan;
    private PosisiKredit? _kredit;
    private CancellationTokenSource? _kreditBatal;
    private IReadOnlyList<Pelanggan> _hasilPelanggan = [];
    private CancellationTokenSource? _cariPelangganBatal;
    private readonly DispatcherTimer _timerCariPelanggan;
    private decimal _uang;

    /// <summary>Diskon nota yang diketik; yang berlaku dipotong ke subtotal, lihat <see cref="HitungNota"/>.</summary>
    private decimal _diskonNota;
    private string? _statusCetak;
    private bool _menyimpan;
    private bool _statusBelumPasti;
    private long? _idDraft;
    private string? _nomorNota;
    private DateTimeOffset _waktuNota;

    /// <summary>Angka yang sedang diketik di keypad; kosong berarti ketikan berikutnya menimpa.</summary>
    private string _ketikan = "";

    public KasirViewModel(
        IProdukApi produkApi, IPenjualanApi penjualanApi, IPelangganApi pelangganApi, SesiKasir sesi,
        PengaturanKasir pengaturan, IPrinterStruk printer, IInvoicePdf invoice, RiwayatViewModel riwayat,
        PengaturanViewModel formulirPengaturan, PelunasanViewModel pelunasan, ParkirViewModel parkir,
        StatusKoneksi koneksi, ILogger<KasirViewModel>? log = null)
    {
        _log = log;
        _invoice = invoice;
        _produkApi = produkApi;
        _penjualanApi = penjualanApi;
        _pelangganApi = pelangganApi;
        // Tunggu kasir berhenti mengetik sebentar, supaya tidak satu permintaan per huruf.
        _timerCariPelanggan = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _timerCariPelanggan.Tick += (_, _) =>
        {
            _timerCariPelanggan.Stop();
            _ = MuatPelangganAsync();
        };
        _sesi = sesi;
        _pengaturan = pengaturan;
        _printer = printer;
        Riwayat = riwayat;
        Pengaturan = formulirPengaturan;
        Pengaturan.Disimpan += Segarkan;
        Pelunasan = pelunasan;
        Parkir = parkir;
        Parkir.MintaLanjut += LanjutkanNota;
        _timerPesan = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        _timerPesan.Tick += (_, _) =>
        {
            _timerPesan.Stop();
            PesanScan = null;
        };
        // Kasir lain di ruang yang sama ikut mengurangi stok; tanpa ini kasir yang menganggur melihat angka lama.
        _timerLatar = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _timerLatar.Tick += (_, _) => _ = MuatDiLatarAsync();
        _timerLatar.Start();

        _koneksi = koneksi;
        _koneksi.Berubah += () =>
        {
            if (_koneksi.Putus) _stokTertinggal = true;
            // Aman dari luar thread UI: WPF meneruskan sendiri perubahan properti biasa.
            OnPropertyChanged(nameof(KoneksiPutus));
            OnPropertyChanged(nameof(KeteranganKoneksi));
        };
        _timerKoneksi = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timerKoneksi.Tick += (_, _) => _ = PeriksaKoneksiAsync();
        _timerKoneksi.Start();
    }

    public RiwayatViewModel Riwayat { get; }
    public PengaturanViewModel Pengaturan { get; }
    public PelunasanViewModel Pelunasan { get; }
    public ParkirViewModel Parkir { get; }

    /// <summary>Setelah pembayaran dimulai, total yang sudah disebut ke pembeli tidak boleh bergeser.</summary>
    [RelayCommand]
    private Task BukaPengaturanAsync() => Pengaturan.BukaAsync(bisaUbahPpn: IsJual && !Terkunci);

    [RelayCommand]
    private async Task MuatAsync()
    {
        GalatDaftar = null;
        await SegarkanStokAsync();
    }

    /// <summary>Seperti <see cref="MuatCommand"/>, tapi tanpa tulisan "Memuat barang…" di atas daftar.</summary>
    private async Task SegarkanStokAsync()
    {
        try
        {
            await MuatKatalogAsync();
        }
        catch (ApiException e)
        {
            if (_semuaProduk.Count == 0) GalatDaftar = e.Message;
            else TampilkanPesan(false, "Stok belum diperbarui. " + e.Message);
        }
    }

    /// <returns>false kalau jawabannya kalah baru dari permintaan lain dan dibuang.</returns>
    private async Task<bool> MuatKatalogAsync()
    {
        var versi = ++_versiKatalog;
        var katalog = await _produkApi.AmbilProdukAsync(IdRuang);
        if (versi != _versiKatalog) return false;
        TerapkanKatalog(katalog);
        return true;
    }

    /// <summary>Diam-diam: gagal berarti dicoba lagi pada detik berikutnya, tanpa pesan ke kasir.</summary>
    private async Task MuatDiLatarAsync()
    {
        if (_sesi is not { User: not null, Ruang: not null } || !IsJual || !Kosong || Terkunci
            || _koneksi.Putus || MuatCommand.IsRunning || DateTime.UtcNow - _katalogDimuat < SelangLatar)
            return;
        // Dicatat sebelum meminta, supaya server yang lambat tidak membuat permintaan menumpuk.
        _katalogDimuat = DateTime.UtcNow;
        try
        {
            await MuatKatalogAsync();
        }
        catch (ApiException)
        {
        }
    }

    // ---------- Koneksi ----------

    public bool KoneksiPutus => _koneksi.Putus;

    public string KeteranganKoneksi =>
        (_stokPer is { } per ? $"Stok terakhir diperbarui pukul {Waktu.Pukul(per)}. " : "") +
        "Aplikasi menyambung lagi sendiri begitu server terjangkau.";

    internal async Task PeriksaKoneksiAsync()
    {
        if (_sesi.User is null) return;
        await _koneksi.PeriksaAsync();
        if (_koneksi.Putus || !_stokTertinggal) return;
        // Kalau keranjang sedang terisi, stoknya diambil begitu keranjang kosong atau saat Bayar ditekan.
        _stokTertinggal = false;
        _katalogDimuat = DateTime.MinValue;
        await MuatDiLatarAsync();
    }

    private long IdRuang => _sesi.Ruang?.Id ?? throw new InvalidOperationException("Ruang belum dipilih");

    private void TerapkanKatalog(IReadOnlyList<Produk> katalog)
    {
        var totalLama = Total;
        _stok.Clear();
        foreach (var produk in katalog) _stok[produk.Id] = produk.Stok;
        foreach (var baris in Baris)
            if (katalog.FirstOrDefault(p => p.Id == baris.Produk.Id) is { } terbaru) baris.Perbarui(terbaru);

        // Barangnya sama: perbarui di tempat, supaya daftar tidak melompat ke atas setiap kali stok disegarkan.
        if (_semuaProduk.Count == katalog.Count && _semuaProduk.Zip(katalog).All(x => x.First.Produk.Id == x.Second.Id))
        {
            foreach (var (item, produk) in _semuaProduk.Zip(katalog)) item.Produk = produk;
        }
        else
        {
            _semuaProduk = [.. katalog.Select(p => new ProdukItemViewModel(this, p))];
            SaringProduk();
        }
        _katalogDimuat = DateTime.UtcNow;
        _stokPer = DateTimeOffset.UtcNow;
        GalatDaftar = null; // Bisa berhasil dimuat di latar setelah kasir melihat pesan gagal.
        Segarkan();
        if (Total != totalLama) TampilkanPesan(false, "Harga di keranjang diperbarui mengikuti server.");
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatDaftar))]
    private string? _galatDaftar;

    public bool AdaGalatDaftar => GalatDaftar is not null;

    // ---------- Daftar barang & scanner ----------

    [ObservableProperty]
    private string _cari = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PetunjukCari), nameof(LabelTombolFokus))]
    private bool _modeFokus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaPesanScan))]
    private string? _pesanScan;

    [ObservableProperty]
    private bool _scanBerhasil;

    public bool AdaPesanScan => PesanScan is not null;
    public string PetunjukCari =>
        ModeFokus ? "Scan atau ketik kode barang, lalu Enter" : "Cari nama barang";
    public string LabelTombolFokus => ModeFokus ? "Mode fokus aktif" : "Mode fokus";

    public IReadOnlyList<ProdukItemViewModel> ProdukTampil { get; private set; } = [];

    partial void OnCariChanged(string value) => SaringProduk();

    private void SaringProduk()
    {
        var kunci = Cari.Trim();
        ProdukTampil = kunci.Length == 0
            ? _semuaProduk
            : [.. _semuaProduk.Where(p => Memuat(p.Produk.Nama, kunci) || Memuat(p.Produk.Kode, kunci))];
        OnPropertyChanged(nameof(ProdukTampil));
    }

    private static bool Memuat(string teks, string kunci) =>
        teks.Contains(kunci, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void GantiModeFokus()
    {
        ModeFokus = !ModeFokus;
        PesanScan = null;
    }

    [RelayCommand]
    private void Scan()
    {
        var kode = Cari.Trim();
        if (kode.Length == 0 || Terkunci) return;

        var produk = (_semuaProduk.FirstOrDefault(p => Sama(p.Produk.Kode, kode))
                      ?? _semuaProduk.FirstOrDefault(p => Sama(p.Produk.Nama, kode)))?.Produk;
        Cari = "";

        if (produk is null)
            TampilkanPesan(false, $"Kode “{kode}” tidak ditemukan.");
        else if (produk.Satuan.Count == 0)
            TampilkanPesan(false, $"{produk.Nama} — belum ada harga.");
        else if (TambahProduk(produk))
            TampilkanPesan(true, $"+1 {produk.Satuan[0].Nama} · {produk.Nama}");
        else
            TampilkanPesan(false, $"{produk.Nama} — stok habis.");
    }

    private static bool Sama(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private void TampilkanPesan(bool berhasil, string teks)
    {
        ScanBerhasil = berhasil;
        PesanScan = teks;
        _timerPesan.Stop();
        _timerPesan.Start();
    }

    // ---------- Keranjang ----------

    /// <summary>Isi nota tidak boleh berubah saat disimpan, saat statusnya belum pasti, dan setelah lunas.</summary>
    public bool Terkunci => _menyimpan || _mengecekStok || _statusBelumPasti || IsSukses;

    public string? NamaKasir => _sesi.User?.NamaLengkap ?? _sesi.User?.Username;
    public string? NamaRuang => _sesi.Ruang?.NamaRuang;

    public string Nota => _nomorNota is null ? "Nota baru" : "Nota " + _nomorNota;
    public ObservableCollection<BarisKeranjangViewModel> Baris { get; } = [];
    public BarisKeranjangViewModel? BarisTerpilih { get; private set; }
    public bool Kosong => Baris.Count == 0;

    public decimal Subtotal => Baris.Sum(b => b.Subtotal);

    private RingkasanNota Ringkasan => HitungNota.Hitung(Subtotal, _diskonNota,
        _pengaturan.Pilihan is { PungutPpn: true, TarifPpn: var tarif } ? tarif : null);

    public decimal DiskonNota => Ringkasan.DiskonNota;
    public decimal Ppn => Ringkasan.Ppn;

    /// <summary>Kalau PPN tidak dipungut, barisnya tidak ditampilkan sama sekali.</summary>
    public bool TampilPpn => _pengaturan.Pilihan.PungutPpn;

    /// <summary>Tanpa PPN dan potongan, subtotal hanya mengulang angka Total.</summary>
    public bool TampilSubtotal => TampilPpn || Subtotal != Total;
    public bool AdaDiskonNota => DiskonNota > 0;
    public string PpnJudul => $"PPN {Format.Angka(_pengaturan.Pilihan.TarifPpn)}%";

    /// <summary>Yang dibayar pembeli, selalu rupiah utuh.</summary>
    public decimal Total => Ringkasan.Total;
    private decimal Pembulatan => Ringkasan.Pembulatan;
    public string SubtotalLabel => Format.Rupiah(Subtotal);
    public string DiskonNotaLabel => DiskonNota > 0 ? "−" + Format.Rupiah(DiskonNota) : Format.Rupiah(0);
    public string PpnLabel => Format.Rupiah(Ppn);
    public string TotalLabel => Format.Rupiah(Total);

    /// <summary>Tanpa "Rp", yang di keranjang ditulis terpisah di tepi kiri.</summary>
    public string TotalAngka => Format.Angka(Total);

    internal bool Tersedia(Produk produk) =>
        produk.Satuan is [var satuan, ..] && SisaDasar(produk) >= satuan.Faktor;

    internal int JumlahMaks(BarisKeranjangViewModel baris, SatuanProduk satuan) =>
        (int)Math.Clamp(SisaDasar(baris.Produk, baris) / satuan.Faktor, 0, 9999);

    private long SisaDasar(Produk produk, BarisKeranjangViewModel? kecuali = null) =>
        _stok.GetValueOrDefault(produk.Id) - Baris.Where(b => b.Produk.Id == produk.Id && b != kecuali)
                           .Sum(b => b.Jumlah * b.Satuan.Faktor);

    /// <returns>false kalau stoknya tidak cukup.</returns>
    internal bool TambahProduk(Produk produk)
    {
        if (Terkunci || !Tersedia(produk)) return false;

        var baris = Baris.FirstOrDefault(b => b.Produk.Id == produk.Id && b.Satuan.Id == produk.Satuan[0].Id);
        if (baris is null)
            Baris.Add(baris = new BarisKeranjangViewModel(this, produk));
        else
            baris.Jumlah++;

        PilihBaris(baris);
        return true;
    }

    internal void PilihBaris(BarisKeranjangViewModel? baris)
    {
        // Barang baru mulai dari mode jumlah, supaya ketikan tidak diam-diam mengubah harga atau diskonnya.
        if (baris != BarisTerpilih) _mode = ModePad.Jumlah;
        BarisTerpilih = baris;
        // Saat tahap bayar, ketikan berisi uang diterima, jadi jangan ikut terhapus.
        if (!IsBayar) _ketikan = "";
        Segarkan();
    }

    internal void HapusBaris(BarisKeranjangViewModel baris)
    {
        if (Terkunci) return;
        Baris.Remove(baris);
        LupakanPeringatanStok();
        PilihBaris(null);
    }

    internal void AturJumlah(BarisKeranjangViewModel baris, int jumlah)
    {
        if (Terkunci) return;
        jumlah = Math.Min(jumlah, JumlahMaks(baris, baris.Satuan));
        if (jumlah <= 0)
        {
            HapusBaris(baris);
            return;
        }
        baris.Jumlah = jumlah;
        LupakanPeringatanStok();
        Segarkan();
    }

    internal void AturSatuan(BarisKeranjangViewModel baris, SatuanProduk satuan)
    {
        var maks = JumlahMaks(baris, satuan);
        if (Terkunci || maks < 1) return;
        // Harga ketikan berlaku untuk satuan lama; satuan lain punya daftar harganya sendiri.
        if (baris.Satuan != satuan) baris.HargaManual = null;
        baris.Satuan = satuan;
        baris.Jumlah = Math.Min(baris.Jumlah, maks);
        LupakanPeringatanStok();
        PilihBaris(baris);
    }

    // ---------- Tahan & lanjutkan ----------

    private bool BisaTahan() => !Kosong && !Terkunci;

    /// <summary>Sisihkan keranjang ini supaya pembeli berikutnya bisa dilayani dulu.</summary>
    [RelayCommand(CanExecute = nameof(BisaTahan))]
    private void Tahan()
    {
        var tersimpan = PindahkanKeParkir();
        if (tersimpan) TampilkanPesan(true, "Nota ditahan. Lanjutkan lewat tombol Ditahan atau F10.");
        else GalatBayar = GagalMenahan;
    }

    private const string GagalMenahan =
        "Nota ditahan, tapi gagal disimpan ke komputer. Lanjutkan sebelum aplikasi ditutup.";

    /// <returns>false kalau notanya hanya ada sampai aplikasi ditutup.</returns>
    private bool PindahkanKeParkir()
    {
        var tersimpan = Parkir.Tahan(new NotaParkir(
            Guid.NewGuid(), IdRuang, DateTimeOffset.UtcNow, NamaKasir, DiskonNota, Total, _idDraft,
            [
                .. Baris.Select(b => new BarisParkir(
                    b.Produk.Id, b.Nama, b.Satuan.Id, b.Jumlah, b.HargaManual, b.DiskonPersen))
            ]));
        Kosongkan();
        return tersimpan;
    }

    private void LanjutkanNota(NotaParkir nota)
    {
        if (Terkunci)
        {
            Parkir.Galat = "Nota di layar kasir masih diproses. Selesaikan dulu, lalu lanjutkan nota ini.";
            return;
        }
        if (_semuaProduk.Count == 0)
        {
            Parkir.Galat = "Daftar barang belum dimuat, jadi harganya belum diketahui. Coba lagi sebentar lagi.";
            return;
        }

        var katalog = _semuaProduk.Select(p => p.Produk).ToDictionary(p => p.Id);
        var isi = nota.Baris.Select(b => (Baris: b, Produk: katalog.GetValueOrDefault(b.IdProduct)))
            .Select(x => (x.Baris, x.Produk, Satuan: x.Produk?.Satuan.FirstOrDefault(s => s.Id == x.Baris.IdSatuan)))
            .ToList();
        if (isi.All(x => x.Satuan is null))
        {
            Parkir.Galat = "Semua barang di nota ini sudah tidak dijual di ruang ini.";
            return;
        }

        // Keranjang yang sedang diisi ikut ditahan, bukan ditimpa.
        List<string> catatan = [];
        if (!Kosong && !PindahkanKeParkir()) catatan.Add(GagalMenahan);
        Kosongkan();
        foreach (var (baris, produk, satuan) in isi)
        {
            if (satuan is null) continue;
            Baris.Add(new BarisKeranjangViewModel(this, produk!)
            {
                Satuan = satuan, Jumlah = baris.Jumlah, HargaManual = baris.HargaManual, DiskonPersen = baris.DiskonPersen
            });
        }
        _diskonNota = nota.DiskonNota;
        _idDraft = nota.IdDraft;
        Parkir.Keluarkan(nota);
        Parkir.Tutup();

        // Jumlah tidak dipotong diam-diam kalau stoknya berkurang; tombol Bayar yang menyebut barang mana yang kurang.
        if (isi.Where(x => x.Satuan is null).Select(x => x.Baris.Nama).ToList() is { Count: > 0 } hilang)
            catatan.Add("Tidak dijual lagi, jadi dikeluarkan: " + string.Join(", ", hilang) + ".");
        if (Total != nota.Total)
            catatan.Add($"Total berubah dari {Format.Rupiah(nota.Total)} menjadi {TotalLabel} sejak nota ditahan.");
        if (catatan.Count > 0) GalatBayar = string.Join(" ", catatan);
        Segarkan();
    }

    // ---------- Keypad ----------

    private static readonly IReadOnlyList<TombolPad> TombolBayar =
    [
        .. new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "C", "0", "Del" }.Select(k => new TombolPad(k, k))
    ];

    /// <summary>Saat menyusun keranjang ada kolom mode di kanan; saat bayar keypad hanya untuk uang diterima.</summary>
    public IReadOnlyList<TombolPad> Tombol => IsBayar ? TombolBayar :
    [
        new("1", "1"), new("2", "2"), new("3", "3"), Mode(ModePad.Jumlah, "Jumlah"),
        new("4", "4"), new("5", "5"), new("6", "6"), Mode(ModePad.Diskon, "% Diskon"),
        new("7", "7"), new("8", "8"), new("9", "9"), Mode(ModePad.Harga, "Harga"),
        new("C", "C"), new("0", "0"), new("00", "00"), new("Del", "Del"),
    ];

    private TombolPad Mode(ModePad mode, string label) => new(mode.ToString(), label, true, _mode == mode);

    public int KolomPad => IsBayar ? 3 : 4;

    public string JudulPad => IsBayar ? "Langkah bayar" : _mode switch
    {
        ModePad.Diskon => "Keypad diskon %",
        ModePad.Harga => "Keypad harga satuan",
        ModePad.DiskonNota => "Keypad diskon nota (Rp)",
        _ => "Keypad jumlah",
    };
    public string KonteksPad => IsBayar
        ? _metode switch
        {
            MetodeBayar.Qris => "Nominal QRIS terkunci",
            MetodeBayar.Bon => _pelanggan is { } p ? "BON atas nama " + p.Nama : "Pilih pelanggan untuk BON",
            _ => "Uang diterima",
        }
        : IsModeDiskonNota ? "Potongan untuk seluruh nota"
        : BarisTerpilih?.Nama ?? "Pilih barang di keranjang dulu";
    public string NilaiPad => IsBayar ? Format.Angka(IsBon ? Total : _uang)
        : IsModeDiskonNota ? Format.Rupiah(DiskonNota)
        : BarisTerpilih is not { } baris ? "0"
        : _mode switch
        {
            ModePad.Diskon => Format.Angka(baris.DiskonPersen) + "%",
            ModePad.Harga => Format.Rupiah(baris.HargaSatuan),
            _ => Format.Angka(baris.Jumlah),
        };
    public bool PadKurang => IsBayar && Kurang;
    public bool TampilPad => !IsQrisBayar && !IsBonBayar;

    [RelayCommand]
    private void Tekan(string tombol)
    {
        if (Terkunci || (!IsBayar && BarisTerpilih is null && !IsModeDiskonNota) || (IsBayar && !IsTunai)) return;

        // Bukan Enum.TryParse: ia juga menerima angka, sehingga "1" terbaca sebagai ModePad.Diskon.
        if (Enum.GetNames<ModePad>().Contains(tombol))
        {
            var mode = Enum.Parse<ModePad>(tombol);
            if (IsBayar) return;
            _mode = mode;
            _ketikan = "";
            Segarkan();
            return;
        }

        if (tombol == "C")
        {
            _ketikan = "";
            TerapkanKetikan(dihapus: true);
            return;
        }

        _ketikan = tombol == "Del"
            ? (_ketikan.Length > 0 ? _ketikan[..^1] : "")
            : (_ketikan + tombol).TrimStart('0');
        var batas = IsBayar ? 9 : _mode switch { ModePad.Diskon => 3, ModePad.Harga or ModePad.DiskonNota => 9, _ => 4 };
        if (_ketikan.Length > batas) _ketikan = _ketikan[..batas];
        TerapkanKetikan(dihapus: false);
    }

    /// <param name="dihapus">Tombol C: jumlah kembali 1, diskon 0, harga ke daftar harga.</param>
    private void TerapkanKetikan(bool dihapus)
    {
        var angka = _ketikan.Length == 0 ? (long?)null : long.Parse(_ketikan);
        if (IsBayar)
        {
            _uang = angka ?? 0;
            Segarkan();
            return;
        }

        if (IsModeDiskonNota)
        {
            // Potongan tidak bisa melebihi belanjaannya; ketikan ikut dipotong supaya angka berikutnya tidak melompat.
            var maks = decimal.Truncate(Subtotal);
            _diskonNota = Math.Min(angka ?? 0, maks);
            if (angka > maks) _ketikan = maks == 0 ? "" : maks.ToString(CultureInfo.InvariantCulture);
            Segarkan();
            return;
        }

        var baris = BarisTerpilih!;
        switch (_mode)
        {
            case ModePad.Jumlah:
                AturJumlah(baris, (int)(angka ?? (dihapus ? 1 : 0)));
                break;
            case ModePad.Diskon:
                baris.DiskonPersen = Math.Min(100, angka ?? 0);
                Segarkan();
                break;
            case ModePad.Harga:
                // Ketikan kosong kembali ke daftar harga; harga nol tidak bisa diketik.
                baris.HargaManual = angka;
                Segarkan();
                break;
        }
    }

    public bool IsModeDiskonNota => IsJual && _mode == ModePad.DiskonNota;

    private bool BisaAturDiskonNota() => IsJual && !Kosong && !Terkunci;

    /// <summary>Keypad beralih ke potongan rupiah untuk seluruh nota; memilih barang lagi kembali ke mode jumlah.</summary>
    [RelayCommand(CanExecute = nameof(BisaAturDiskonNota))]
    private void AturDiskonNota()
    {
        BarisTerpilih = null;
        _mode = ModePad.DiskonNota;
        _ketikan = "";
        Segarkan();
    }

    // ---------- Pembayaran ----------

    public bool IsJual => _tahap == TahapKasir.Jual;
    public bool IsBayar => _tahap == TahapKasir.Bayar;
    public bool IsSukses => _tahap == TahapKasir.Sukses;
    public bool IsTunai => _metode == MetodeBayar.Tunai;
    public bool IsQris => _metode == MetodeBayar.Qris;
    public bool IsBon => _metode == MetodeBayar.Bon;
    public bool IsTunaiBayar => IsBayar && IsTunai;
    public bool IsQrisBayar => IsBayar && IsQris;
    public bool IsBonBayar => IsBayar && IsBon;

    private bool Kurang => IsTunai && _uang < Total;
    public string KembaliJudul => IsBon ? "Belum dibayar" : Kurang ? "Kurang" : "Kembalian";
    public string KembaliLabel => Format.Rupiah(IsTunai ? Math.Abs(_uang - Total) : IsBon ? Total : 0);
    public string QrisLabel => $"Nominal terkunci di {TotalLabel}.";
    public string BayarLabel => _mengecekStok ? "Mengecek stok…" : Total > 0 ? "Bayar " + TotalLabel : "Bayar";
    public string SelesaiLabel => _menyimpan ? "Menyimpan…"
        : _statusBelumPasti ? "Coba lagi"
        : _metode switch
        {
            MetodeBayar.Qris => "Sudah dibayar",
            MetodeBayar.Bon => _pelanggan is null ? "Pilih pelanggan dulu"
                : MelampauiPlafon ? "Melebihi plafon kredit"
                : "Catat sebagai BON",
            _ => "Selesaikan pembayaran",
        };
    public string JudulSukses => IsBon ? "BON dicatat" : "Pembayaran diterima";
    public string RingkasanSukses => IsBon
        ? $"BON · {_pelanggan?.Nama} · {TotalLabel} · {Baris.Count} barang"
        : $"{(IsQris ? "QRIS" : "Tunai")} · {TotalLabel} · {Baris.Count} barang";
    public string PrinterLabel => _statusCetak
        ?? (_pengaturan.Pilihan.Printer is { } nama ? "Printer: " + nama : "Printer struk belum dipilih.");

    /// <summary>Uang pas, lalu pembulatan ke 50 ribu dan 100 ribu di atasnya.</summary>
    public IReadOnlyList<UangCepat> PilihanUang =>
        [.. HitungNota.UangCepat(Total).Select((n, i) => new UangCepat(i == 0 ? "Uang pas" : Format.Rupiah(n), n))];

    /// <summary>Tombol pintas yang berlaku di tahap ini, supaya kasir tidak perlu menghafalnya.</summary>
    public string PintasanLabel => IsBayar
        ? "F4 selesai · F6 tunai · F7 QRIS · F8 BON · Esc kembali"
        : "F2 cari · F3 riwayat · F4 bayar · F5 diskon · F10 tahan";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatBayar))]
    private string? _galatBayar;

    public bool AdaGalatBayar => GalatBayar is not null;

    private bool BisaBayar() => IsJual && !Kosong && !Terkunci;
    private bool BisaSelesai() => IsBayar && !Kosong && !Kurang && (!IsBon || (_pelanggan is not null && !MelampauiPlafon));

    /// <summary>
    /// Stok diambil ulang dulu, supaya barang yang sudah dihabiskan kasir lain ketahuan
    /// sebelum total disebut ke pembeli, bukan saat posting ditolak.
    /// </summary>
    [RelayCommand(CanExecute = nameof(BisaBayar))]
    private async Task BayarAsync()
    {
        GalatBayar = null;
        _mengecekStok = true;
        Segarkan();
        bool segar;
        try
        {
            segar = await MuatKatalogAsync();
        }
        catch (ApiException)
        {
            segar = false;
        }
        finally
        {
            _mengecekStok = false;
        }

        var kurang = Baris.Where(b => b.Jumlah > JumlahMaks(b, b.Satuan)).ToList();
        if (kurang.Count > 0)
        {
            GalatBayar = "Stok sudah berubah. Kurangi dulu: " + string.Join(", ",
                kurang.Select(b => JumlahMaks(b, b.Satuan) is var sisa && sisa == 0
                    ? $"{b.Nama} (habis)"
                    : $"{b.Nama} (sisa {Format.Angka(sisa)} {b.Satuan.Nama})"));
            Segarkan();
            return;
        }

        PindahTahap(TahapKasir.Bayar);
        // Server tetap memeriksa saldo saat posting, jadi kasir cukup diberi tahu.
        if (!segar) GalatBayar = "Stok belum bisa dicek ulang. Server tetap memeriksanya saat nota disimpan.";
    }

    /// <summary>Peringatan stok di atas tombol Bayar tidak berlaku lagi begitu keranjang diubah.</summary>
    private void LupakanPeringatanStok()
    {
        if (IsJual) GalatBayar = null;
    }

    [RelayCommand]
    private void BatalBayar()
    {
        if (!Terkunci) PindahTahap(TahapKasir.Jual);
    }

    private void PindahTahap(TahapKasir tahap)
    {
        _tahap = tahap;
        _uang = 0;
        _ketikan = "";
        GalatBayar = null;
        Segarkan();
    }

    [RelayCommand]
    private void PilihTunai() => PilihMetode(MetodeBayar.Tunai);

    [RelayCommand]
    private void PilihQris() => PilihMetode(MetodeBayar.Qris);

    [RelayCommand]
    private void PilihBon()
    {
        PilihMetode(MetodeBayar.Bon);
        if (IsBon && _hasilPelanggan.Count == 0) _ = MuatPelangganAsync();
    }

    private void PilihMetode(MetodeBayar metode)
    {
        if (Terkunci) return;
        _metode = metode;
        if (metode != MetodeBayar.Tunai)
        {
            _uang = 0;
            _ketikan = "";
        }
        GalatBayar = null;
        Segarkan();
    }

    // ---------- Pelanggan BON ----------

    [ObservableProperty]
    private string _cariPelanggan = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatPelanggan))]
    private string? _galatPelanggan;

    public bool AdaGalatPelanggan => GalatPelanggan is not null;
    public bool MemuatPelanggan { get; private set; }

    public IReadOnlyList<PilihanPelanggan> DaftarPelanggan =>
        [.. _hasilPelanggan.Select(p => new PilihanPelanggan(p, p.Id == _pelanggan?.Id))];

    public bool PelangganKosong => !MemuatPelanggan && GalatPelanggan is null && _hasilPelanggan.Count == 0;
    public string PelangganKosongLabel => CariPelanggan.Trim().Length == 0
        ? "Belum ada pelanggan terdaftar."
        : $"Tidak ada pelanggan “{CariPelanggan.Trim()}”.";

    /// <summary>Nama yang diketik belum terdaftar persis: tawarkan untuk langsung didaftarkan.</summary>
    public bool BisaDaftarPelanggan => !MemuatPelanggan && CariPelanggan.Trim() is { Length: > 0 } nama
        && !_hasilPelanggan.Any(p => p.Nama.Equals(nama, StringComparison.OrdinalIgnoreCase));
    public string DaftarPelangganLabel => $"+ Daftarkan “{CariPelanggan.Trim()}”";

    partial void OnCariPelangganChanged(string value)
    {
        _timerCariPelanggan.Stop();
        _timerCariPelanggan.Start();
    }

    private async Task MuatPelangganAsync()
    {
        _cariPelangganBatal?.Cancel();
        var batal = _cariPelangganBatal = new CancellationTokenSource();
        MemuatPelanggan = true;
        GalatPelanggan = null;
        Segarkan();
        try
        {
            var hasil = await _pelangganApi.CariAsync(CariPelanggan.Trim(), batal.Token);
            if (batal.IsCancellationRequested) return;
            _hasilPelanggan = hasil;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ApiException e)
        {
            if (batal.IsCancellationRequested) return;
            GalatPelanggan = e.Message;
        }
        MemuatPelanggan = false;
        Segarkan();
    }

    [RelayCommand]
    private void PilihPelanggan(PilihanPelanggan pilihan)
    {
        if (Terkunci) return;
        GantiPelanggan(pilihan.Pelanggan);
    }

    private void GantiPelanggan(Pelanggan? pelanggan)
    {
        _pelanggan = pelanggan;
        _kredit = null;
        GalatBayar = null;
        Segarkan();
        if (pelanggan is not null) _ = MuatKreditAsync(pelanggan);
    }

    // ---------- Plafon kredit ----------

    public bool MemuatKredit { get; private set; }
    public bool TampilKredit => IsBonBayar && _pelanggan is not null;

    /// <summary>
    /// Server menolak BON yang membuat piutang melampaui plafon, tanpa jalur tembus.
    /// Kalau piutangnya belum bisa dibaca, server yang memutuskan saat posting.
    /// </summary>
    public bool MelampauiPlafon => _kredit is { } k && !k.Cukup(Total);

    public string InfoKredit => _pelanggan is null ? ""
        : MemuatKredit ? "Mengecek piutang pelanggan…"
        : _kredit is not { } k ? "Piutang pelanggan belum bisa dicek. Server tetap memeriksa plafonnya."
        : k.Plafon is not { } plafon ? $"Tanpa batas kredit · piutang berjalan {Format.Rupiah(k.Piutang)}"
        : MelampauiPlafon
            ? $"Melebihi plafon {Format.Rupiah(plafon)}. Piutang berjalan {Format.Rupiah(k.Piutang)}, " +
              $"sisa {Format.Rupiah(Math.Max(0, k.Sisa!.Value))}, nota ini {TotalLabel}."
            : $"Plafon {Format.Rupiah(plafon)} · piutang berjalan {Format.Rupiah(k.Piutang)} · sisa {Format.Rupiah(k.Sisa!.Value)}";

    private async Task MuatKreditAsync(Pelanggan pelanggan)
    {
        _kreditBatal?.Cancel();
        var batal = _kreditBatal = new CancellationTokenSource();
        MemuatKredit = true;
        Segarkan();
        PosisiKredit? posisi = null;
        try
        {
            var piutang = await _pelangganApi.PiutangAsync(pelanggan.Id, batal.Token);
            posisi = new PosisiKredit(
                pelanggan.PlafonKredit is { } plafon ? ErpHttp.Desimal(plafon) : null, piutang);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ApiException)
        {
            // Dibiarkan kosong: kasir tetap boleh mencoba, server yang menegakkan plafon.
        }
        if (batal.IsCancellationRequested || _pelanggan?.Id != pelanggan.Id) return;
        _kredit = posisi;
        MemuatKredit = false;
        Segarkan();
    }

    [RelayCommand]
    private async Task DaftarPelangganAsync()
    {
        var nama = CariPelanggan.Trim();
        if (Terkunci || nama.Length == 0) return;
        GalatPelanggan = null;
        try
        {
            var baru = await _pelangganApi.BuatAsync(nama);
            _hasilPelanggan = [baru, .. _hasilPelanggan];
            GantiPelanggan(baru);
            return;
        }
        catch (ApiException e)
        {
            GalatPelanggan = e.Message;
        }
        Segarkan();
    }

    [RelayCommand]
    private void PilihUang(UangCepat pilihan)
    {
        if (Terkunci) return;
        _uang = pilihan.Nilai;
        _ketikan = ((long)pilihan.Nilai).ToString();
        Segarkan();
    }

    [RelayCommand(CanExecute = nameof(BisaSelesai))]
    private async Task SelesaiAsync()
    {
        GalatBayar = null;
        _menyimpan = true;
        Segarkan();

        var muatUlang = false;
        try
        {
            // Kalau posting sebelumnya belum pasti, isi nota tidak boleh disentuh: cukup posting ulang id yang sama.
            if (!_statusBelumPasti)
            {
                var draft = await _penjualanApi.SimpanDraftAsync(_idDraft, SusunNota());
                _idDraft = draft.Id;
                var totalServer = ErpHttp.Desimal(draft.Total);
                if (totalServer != Total)
                {
                    _log?.LogError("Total draft id {Id} berbeda: server {Server}, layar {Layar}",
                        draft.Id, totalServer, Total);
                    throw new ApiException(
                        $"Total di server {Format.Rupiah(totalServer)}, berbeda dengan layar ini. Nota belum disimpan.",
                        HttpStatusCode.UnprocessableEntity);
                }
            }

            var nota = await _penjualanApi.PostingAsync(_idDraft!.Value);
            _statusBelumPasti = false;
            _nomorNota = nota.Nomor;
            _waktuNota = DateTimeOffset.UtcNow;
            _tahap = TahapKasir.Sukses;
        }
        catch (StatusBelumPastiException e)
        {
            _statusBelumPasti = true;
            GalatBayar = e.Message;
        }
        catch (ApiException e)
        {
            GalatBayar = e.Message;
            // Sesi habis tidak menjawab apakah posting sebelumnya berhasil.
            if (e.Status != HttpStatusCode.Unauthorized) _statusBelumPasti = false;
            // Draft sudah tidak bisa dipakai (misalnya dibatalkan orang lain): percobaan berikutnya membuat yang baru.
            if (e.Status is HttpStatusCode.Conflict or HttpStatusCode.NotFound) _idDraft = null;
            // Penolakan paling umum adalah stok yang sudah berubah, jadi tampilkan angka terbarunya.
            muatUlang = e.Status == HttpStatusCode.BadRequest;
        }
        finally
        {
            _menyimpan = false;
            Segarkan();
        }

        if (muatUlang) await SegarkanStokAsync();
    }

    private PenjualanRequest SusunNota() => new(
        Waktu.HariIni.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IdRuang,
        IsBon ? _pelanggan!.Id : null,
        // Kontrak belum membedakan QRIS dari tunai; BON dicatat sebagai piutang pelanggan.
        IsBon ? "KREDIT" : "TUNAI",
        ErpHttp.Desimal(DiskonNota),
        ErpHttp.Desimal(Ppn),
        ErpHttp.Desimal(Pembulatan),
        [
            .. Baris.Select(b => new PenjualanDetailInput(
                b.Produk.Id, b.Satuan.Id, b.Jumlah.ToString(CultureInfo.InvariantCulture),
                // id_harga_jual mencatat asal harga; harga ketikan tidak berasal dari daftar harga mana pun.
                b.HargaDiubah ? null : b.Satuan.IdHargaJual, ErpHttp.Desimal(b.HargaSatuan),
                ErpHttp.Desimal(b.Diskon)))
        ]);

    [RelayCommand]
    private async Task CetakStrukAsync()
    {
        if (_pengaturan.Pilihan.Printer is not { } nama)
        {
            await BukaPengaturanAsync();
            return;
        }

        var struk = SusunStruk();
        _statusCetak = "Mencetak…";
        Segarkan();
        string status;
        try
        {
            await _printer.CetakAsync(nama, _pengaturan.Pilihan.Kertas, struk);
            status = "Struk dikirim ke " + nama;
        }
        catch (PrinterException e)
        {
            status = e.Message;
        }
        if (_nomorNota != struk.Nomor) return; // Kasir sudah lanjut ke transaksi berikutnya.
        _statusCetak = status;
        Segarkan();
    }

    private Struk SusunStruk()
    {
        List<(string, string)> rincian = [("Subtotal", SubtotalLabel)];
        if (DiskonNota > 0) rincian.Add(("Diskon nota", DiskonNotaLabel));
        if (_pengaturan.Pilihan.PungutPpn) rincian.Add((PpnJudul, PpnLabel));
        if (Pembulatan != 0) rincian.Add(("Pembulatan", Format.Rupiah(Pembulatan)));

        return new Struk(
            _sesi.Ruang!.NamaUnitKerja, _sesi.Ruang.NamaRuang, _nomorNota!, Waktu.Label(_waktuNota), NamaKasir ?? "-",
            IsBon ? _pelanggan!.Nama : null,
            [
                .. Baris.Select(b => new BarisStruk(
                    b.DiskonPersen > 0 ? $"{b.Produk.Nama} (diskon {Format.Angka(b.DiskonPersen)}%)" : b.Produk.Nama,
                    $"{Format.Angka(b.Jumlah)} {b.Satuan.Nama}", Format.Angka(b.HargaSatuan),
                    Format.Angka(b.Subtotal)))
            ],
            rincian, TotalLabel,
            _metode switch
            {
                MetodeBayar.Qris => [("QRIS", TotalLabel)],
                MetodeBayar.Bon => [("BON", TotalLabel), ("Status", "Belum dibayar")],
                _ => [("Tunai", Format.Rupiah(_uang)), ("Kembalian", KembaliLabel)],
            });
    }

    /// <summary>Invoice A4 dari nota yang baru lunas, disimpan sebagai PDF lalu dibuka.</summary>
    [RelayCommand]
    private async Task SimpanInvoiceAsync()
    {
        if (!IsSukses) return;
        var struk = SusunStruk();
        _statusCetak = "Menyimpan invoice…";
        Segarkan();
        string status;
        try
        {
            status = RiwayatViewModel.PesanInvoice(await _invoice.SimpanAsync(struk));
        }
        catch (InvoiceException e)
        {
            status = e.Message;
        }
        if (_nomorNota != struk.Nomor) return; // Kasir sudah lanjut ke transaksi berikutnya.
        _statusCetak = status;
        Segarkan();
    }

    [RelayCommand]
    private void TransaksiBaru()
    {
        foreach (var baris in Baris)
            _stok[baris.Produk.Id] = _stok.GetValueOrDefault(baris.Produk.Id) - baris.Jumlah * baris.Satuan.Faktor;
        Kosongkan();
        // Pengurangan di atas hanya nota kasir ini; stok dari server ikut menghitung kasir lain di ruang yang sama.
        _ = SegarkanStokAsync();
    }

    private void Kosongkan()
    {
        Baris.Clear();
        BarisTerpilih = null;
        _mode = ModePad.Jumlah;
        _statusCetak = null;
        _idDraft = null;
        _nomorNota = null;
        _diskonNota = 0;
        Cari = "";
        // Pembeli berikutnya belum tentu ngebon: jangan sampai nota tunai ikut tercatat sebagai piutang.
        if (IsBon) _metode = MetodeBayar.Tunai;
        _pelanggan = null;
        _kreditBatal?.Cancel();
        _kredit = null;
        MemuatKredit = false;
        CariPelanggan = "";
        PindahTahap(TahapKasir.Jual);
    }

    /// <summary>Mulai bersih untuk kasir atau ruang lain.</summary>
    public void Reset()
    {
        Parkir.Muat();
        // Nota yang statusnya belum pasti tetap harus diselesaikan, siapa pun yang masuk.
        if (_statusBelumPasti) return;
        _semuaProduk = [];
        _stokPer = null;
        _stok.Clear();
        _versiKatalog++; // Jawaban yang masih di jalan milik ruang sebelumnya.
        _metode = MetodeBayar.Tunai;
        _hasilPelanggan = [];
        Kosongkan();
    }

    // ---------- Keluar akun ----------

    public event Action? MintaKeluar;

    private bool BisaKeluar() => Kosong && !Terkunci;

    [RelayCommand(CanExecute = nameof(BisaKeluar))]
    private void Keluar() => MintaKeluar?.Invoke();

    /// <summary>Hampir semua label bergantung pada isi keranjang, jadi disegarkan sekaligus.</summary>
    private void Segarkan()
    {
        OnPropertyChanged(string.Empty);
        foreach (var baris in Baris) baris.Segarkan();
        foreach (var produk in _semuaProduk) produk.Segarkan();
        BayarCommand.NotifyCanExecuteChanged();
        SelesaiCommand.NotifyCanExecuteChanged();
        AturDiskonNotaCommand.NotifyCanExecuteChanged();
        TahanCommand.NotifyCanExecuteChanged();
        KeluarCommand.NotifyCanExecuteChanged();
    }
}
