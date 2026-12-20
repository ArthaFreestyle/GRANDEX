using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

public enum TahapKasir { Jual, Bayar, Sukses }

public record UangCepat(string Label, decimal Nilai);

public partial class KasirViewModel : ObservableObject
{
    private static readonly TimeSpan UmurKatalog = TimeSpan.FromMinutes(5);

    private readonly IProdukApi _produkApi;
    private readonly IPenjualanApi _penjualanApi;
    private readonly SesiKasir _sesi;
    private readonly PengaturanKasir _pengaturan;
    private readonly IPrinterStruk _printer;
    private readonly DispatcherTimer _timerPesan;
    private IReadOnlyList<ProdukItemViewModel> _semuaProduk = [];
    private DateTime _katalogDimuat;

    /// <summary>Stok per produk dalam satuan dasar, belum dikurangi isi keranjang.</summary>
    private readonly Dictionary<long, long> _stok = [];

    private TahapKasir _tahap = TahapKasir.Jual;
    private bool _langganan;
    private bool _qris;
    private decimal _uang;
    private string? _statusCetak;
    private bool _menyimpan;
    private bool _statusBelumPasti;
    private long? _idDraft;
    private string? _nomorNota;
    private DateTimeOffset _waktuNota;

    /// <summary>Angka yang sedang diketik di keypad; kosong berarti ketikan berikutnya menimpa.</summary>
    private string _ketikan = "";

    public KasirViewModel(
        IProdukApi produkApi, IPenjualanApi penjualanApi, SesiKasir sesi, PengaturanKasir pengaturan,
        IPrinterStruk printer, RiwayatViewModel riwayat, PengaturanViewModel formulirPengaturan)
    {
        _produkApi = produkApi;
        _penjualanApi = penjualanApi;
        _sesi = sesi;
        _pengaturan = pengaturan;
        _printer = printer;
        Riwayat = riwayat;
        Pengaturan = formulirPengaturan;
        Pengaturan.Disimpan += Segarkan;
        _timerPesan = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        _timerPesan.Tick += (_, _) =>
        {
            _timerPesan.Stop();
            PesanScan = null;
        };
    }

    public RiwayatViewModel Riwayat { get; }
    public PengaturanViewModel Pengaturan { get; }

    /// <summary>Setelah pembayaran dimulai, total yang sudah disebut ke pembeli tidak boleh bergeser.</summary>
    [RelayCommand]
    private Task BukaPengaturanAsync() => Pengaturan.BukaAsync(bisaUbahPpn: IsJual && !Terkunci);

    [RelayCommand]
    private async Task MuatAsync()
    {
        GalatDaftar = null;
        try
        {
            TerapkanKatalog(await _produkApi.AmbilProdukAsync(IdRuang));
        }
        catch (ApiException e)
        {
            if (_semuaProduk.Count == 0) GalatDaftar = e.Message;
            else TampilkanPesan(false, "Stok belum diperbarui. " + e.Message);
        }
    }

    private long IdRuang => _sesi.Ruang?.Id ?? throw new InvalidOperationException("Ruang belum dipilih");

    private void TerapkanKatalog(IReadOnlyList<Produk> katalog)
    {
        var totalLama = Total;
        _stok.Clear();
        foreach (var produk in katalog) _stok[produk.Id] = produk.Stok;
        foreach (var baris in Baris)
            if (katalog.FirstOrDefault(p => p.Id == baris.Produk.Id) is { } terbaru) baris.Perbarui(terbaru);

        _semuaProduk = [.. katalog.Select(p => new ProdukItemViewModel(this, p))];
        _katalogDimuat = DateTime.UtcNow;
        SaringProduk();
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
    public bool Terkunci => _menyimpan || _statusBelumPasti || IsSukses;

    public string? NamaKasir => _sesi.User?.NamaLengkap ?? _sesi.User?.Username;
    public string? NamaRuang => _sesi.Ruang?.NamaRuang;

    public string Nota => _nomorNota is null ? "Nota baru" : "Nota " + _nomorNota;
    public ObservableCollection<BarisKeranjangViewModel> Baris { get; } = [];
    public BarisKeranjangViewModel? BarisTerpilih { get; private set; }
    public bool Kosong => Baris.Count == 0;
    public bool HargaUmum => !_langganan;
    public bool HargaLangganan => _langganan;

    public decimal Subtotal => Baris.Sum(b => b.Subtotal);
    public decimal Ppn => _pengaturan.Pilihan is { PungutPpn: true, TarifPpn: var tarif }
        ? Math.Round(Subtotal * tarif / 100, MidpointRounding.AwayFromZero)
        : 0;
    public string PpnJudul => _pengaturan.Pilihan is { PungutPpn: true, TarifPpn: var tarif }
        ? $"PPN {Format.Angka(tarif)}%"
        : "PPN tidak dipungut";

    /// <summary>Yang dibayar pembeli, selalu rupiah utuh.</summary>
    public decimal Total => Math.Round(Subtotal + Ppn, MidpointRounding.AwayFromZero);
    private decimal Pembulatan => Total - Subtotal - Ppn;
    public string SubtotalLabel => Format.Rupiah(Subtotal);
    public string PpnLabel => Format.Rupiah(Ppn);
    public string TotalLabel => Format.Rupiah(Total);

    /// <summary>Harga langganan: diskon 7%, dibulatkan ke ratusan.</summary>
    internal decimal Harga(SatuanProduk satuan) => _langganan
        ? Math.Round(satuan.HargaJual * 0.93m / 100, MidpointRounding.AwayFromZero) * 100
        : satuan.HargaJual;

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
        BarisTerpilih = baris;
        // Saat tahap bayar, ketikan berisi uang diterima, jadi jangan ikut terhapus.
        if (!IsBayar) _ketikan = "";
        Segarkan();
    }

    internal void HapusBaris(BarisKeranjangViewModel baris)
    {
        if (Terkunci) return;
        Baris.Remove(baris);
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
        Segarkan();
    }

    internal void AturSatuan(BarisKeranjangViewModel baris, SatuanProduk satuan)
    {
        var maks = JumlahMaks(baris, satuan);
        if (Terkunci || maks < 1) return;
        baris.Satuan = satuan;
        baris.Jumlah = Math.Min(baris.Jumlah, maks);
        PilihBaris(baris);
    }

    [RelayCommand]
    private void PakaiHargaUmum() => AturHarga(false);

    [RelayCommand]
    private void PakaiHargaLangganan() => AturHarga(true);

    private void AturHarga(bool langganan)
    {
        if (Terkunci) return;
        _langganan = langganan;
        Segarkan();
    }

    // ---------- Keypad ----------

    public IReadOnlyList<string> Tombol { get; } =
        ["1", "2", "3", "4", "5", "6", "7", "8", "9", "C", "0", "Del"];

    public string JudulPad => IsBayar ? "Langkah bayar" : "Keypad jumlah";
    public string KonteksPad => IsBayar
        ? (_qris ? "Nominal QRIS terkunci" : "Uang diterima")
        : BarisTerpilih?.Nama ?? "Pilih barang di keranjang dulu";
    public string NilaiPad => Format.Angka(IsBayar ? _uang : BarisTerpilih?.Jumlah ?? 0);
    public bool PadKurang => IsBayar && Kurang;
    public bool TampilPad => !IsQrisBayar;

    [RelayCommand]
    private void Tekan(string tombol)
    {
        if (Terkunci || (!IsBayar && BarisTerpilih is null)) return;

        if (tombol == "C")
        {
            _ketikan = "";
            TerapkanKetikan(jumlahSaatKosong: 1);
            return;
        }

        _ketikan = tombol == "Del"
            ? (_ketikan.Length > 0 ? _ketikan[..^1] : "")
            : (_ketikan + tombol).TrimStart('0');
        var batas = IsBayar ? 9 : 4;
        if (_ketikan.Length > batas) _ketikan = _ketikan[..batas];
        TerapkanKetikan(jumlahSaatKosong: 0);
    }

    private void TerapkanKetikan(int jumlahSaatKosong)
    {
        if (IsBayar)
        {
            _uang = _ketikan.Length == 0 ? 0 : long.Parse(_ketikan);
            Segarkan();
        }
        else
        {
            AturJumlah(BarisTerpilih!, _ketikan.Length == 0 ? jumlahSaatKosong : int.Parse(_ketikan));
        }
    }

    // ---------- Pembayaran ----------

    public bool IsJual => _tahap == TahapKasir.Jual;
    public bool IsBayar => _tahap == TahapKasir.Bayar;
    public bool IsSukses => _tahap == TahapKasir.Sukses;
    public bool IsTunai => !_qris;
    public bool IsQris => _qris;
    public bool IsTunaiBayar => IsBayar && !_qris;
    public bool IsQrisBayar => IsBayar && _qris;

    private bool Kurang => !_qris && _uang < Total;
    public string KembaliJudul => Kurang ? "Kurang" : "Kembalian";
    public string KembaliLabel => Format.Rupiah(_qris ? 0 : Math.Abs(_uang - Total));
    public string QrisLabel => $"Nominal terkunci di {TotalLabel}.";
    public string BayarLabel => Total > 0 ? "Bayar " + TotalLabel : "Bayar";
    public string SelesaiLabel => _menyimpan ? "Menyimpan…"
        : _statusBelumPasti ? "Coba lagi"
        : _qris ? "Sudah dibayar" : "Selesaikan pembayaran";
    public string RingkasanSukses => $"{(_qris ? "QRIS" : "Tunai")} · {TotalLabel} · {Baris.Count} barang";
    public string PrinterLabel => _statusCetak
        ?? (_pengaturan.Pilihan.Printer is { } nama ? "Printer: " + nama : "Printer struk belum dipilih.");

    /// <summary>Uang pas, lalu pembulatan ke 50 ribu dan 100 ribu di atasnya.</summary>
    public IReadOnlyList<UangCepat> PilihanUang =>
    [
        .. new[] { Total, BulatkanKeAtas(Total, 50_000), BulatkanKeAtas(Total, 100_000) }
            .Distinct()
            .Where(n => n > 0)
            .Select((n, i) => new UangCepat(i == 0 ? "Uang pas" : Format.Rupiah(n), n))
    ];

    private static decimal BulatkanKeAtas(decimal nilai, decimal kelipatan) =>
        Math.Ceiling(nilai / kelipatan) * kelipatan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatBayar))]
    private string? _galatBayar;

    public bool AdaGalatBayar => GalatBayar is not null;

    private bool BisaBayar() => IsJual && !Kosong;
    private bool BisaSelesai() => IsBayar && !Kosong && !Kurang;

    [RelayCommand(CanExecute = nameof(BisaBayar))]
    private void Bayar() => PindahTahap(TahapKasir.Bayar);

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
    private void PilihTunai()
    {
        if (Terkunci) return;
        _qris = false;
        Segarkan();
    }

    [RelayCommand]
    private void PilihQris()
    {
        if (Terkunci) return;
        _qris = true;
        _uang = 0;
        _ketikan = "";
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
                    throw new ApiException(
                        $"Total di server {Format.Rupiah(totalServer)}, berbeda dengan layar ini. Nota belum disimpan.",
                        HttpStatusCode.UnprocessableEntity);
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

        if (muatUlang) await MuatAsync();
    }

    private PenjualanRequest SusunNota() => new(
        Waktu.HariIni.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IdRuang,
        "TUNAI", // Kontrak belum membedakan QRIS; KREDIT khusus piutang pelanggan.
        ErpHttp.Desimal(Ppn),
        ErpHttp.Desimal(Pembulatan),
        [
            .. Baris.Select(b => new PenjualanDetailInput(
                b.Produk.Id, b.Satuan.Id, b.Jumlah.ToString(CultureInfo.InvariantCulture),
                b.Satuan.IdHargaJual, ErpHttp.Desimal(Harga(b.Satuan))))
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
        if (_pengaturan.Pilihan.PungutPpn) rincian.Add((PpnJudul, PpnLabel));
        if (Pembulatan != 0) rincian.Add(("Pembulatan", Format.Rupiah(Pembulatan)));

        return new Struk(
            _sesi.Ruang!.NamaUnitKerja, _sesi.Ruang.NamaRuang, _nomorNota!, Waktu.Label(_waktuNota), NamaKasir ?? "-",
            [
                .. Baris.Select(b => new BarisStruk(
                    b.Produk.Nama, $"{Format.Angka(b.Jumlah)} {b.Satuan.Nama}", Format.Angka(Harga(b.Satuan)),
                    Format.Angka(b.Subtotal)))
            ],
            rincian, TotalLabel,
            _qris ? [("QRIS", TotalLabel)] : [("Tunai", Format.Rupiah(_uang)), ("Kembalian", KembaliLabel)]);
    }

    [RelayCommand]
    private void TransaksiBaru()
    {
        foreach (var baris in Baris)
            _stok[baris.Produk.Id] = _stok.GetValueOrDefault(baris.Produk.Id) - baris.Jumlah * baris.Satuan.Faktor;
        Kosongkan();
        if (DateTime.UtcNow - _katalogDimuat > UmurKatalog) MuatCommand.Execute(null);
    }

    private void Kosongkan()
    {
        Baris.Clear();
        BarisTerpilih = null;
        _statusCetak = null;
        _idDraft = null;
        _nomorNota = null;
        Cari = "";
        PindahTahap(TahapKasir.Jual);
    }

    /// <summary>Mulai bersih untuk kasir atau ruang lain.</summary>
    public void Reset()
    {
        // Nota yang statusnya belum pasti tetap harus diselesaikan, siapa pun yang masuk.
        if (_statusBelumPasti) return;
        _semuaProduk = [];
        _stok.Clear();
        _langganan = false;
        _qris = false;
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
        KeluarCommand.NotifyCanExecuteChanged();
    }
}
