using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

/// <summary>Formulir pengaturan. Tidak ada yang berubah sampai Simpan ditekan.</summary>
public partial class PengaturanViewModel(PengaturanKasir pengaturan, IPrinterStruk printer) : ObservableObject
{
    public event Action? Disimpan;

    [ObservableProperty]
    private bool _terbuka;

    /// <summary>false selama pembayaran, supaya total yang sudah disebut ke pembeli tidak bergeser.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PpnTerkunci))]
    private bool _bisaUbahPpn;

    public bool PpnTerkunci => !BisaUbahPpn;

    [ObservableProperty]
    private bool _pungutPpn;

    [ObservableProperty]
    private string _tarif = "";

    // Identitas penjual di kop invoice. Server belum menyimpannya, jadi diisi per komputer kasir.
    [ObservableProperty]
    private string _alamat = "";

    [ObservableProperty]
    private string _telepon = "";

    [ObservableProperty]
    private string _npwp = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaPesan))]
    private string? _pesan;

    [ObservableProperty]
    private bool _pesanGalat;

    public bool AdaPesan => Pesan is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TanpaPrinter))]
    private IReadOnlyList<PilihanFilter<string>>? _printer;

    public bool TanpaPrinter => Printer is { Count: 0 };

    public IReadOnlyList<PilihanFilter<UkuranKertas>> Kertas { get; } =
        [new("Otomatis", UkuranKertas.Otomatis), new("58 mm", UkuranKertas.Mm58), new("80 mm", UkuranKertas.Mm80)];

    private UkuranKertas KertasTerpilih => Kertas.First(k => k.Terpilih).Nilai;

    /// <summary>Lebar area cetak printer terpilih dalam mm; null kalau belum atau tidak terbaca.</summary>
    private double? _lebarCetak;

    public string KeteranganKertas
    {
        get
        {
            if (PrinterTerpilih is null) return "Pilih printer dulu untuk mendeteksi ukurannya.";
            if (_lebarCetak is not { } lebar)
                return "Ukuran printer ini tidak terbaca. Pilih sesuai kertas yang terpasang.";
            var muat80 = DokumenStruk.MuatKolom(lebar);
            return $"Area cetak printer ini {Format.Angka(Math.Round((decimal)lebar))} mm" + (muat80, KertasTerpilih) switch
            {
                (false, UkuranKertas.Mm80) => ". Terlalu sempit untuk format 80 mm, jadi struk tetap memakai format 58 mm.",
                (false, _) => ", memakai format 58 mm.",
                (true, UkuranKertas.Mm58) => ". Struk dicetak sempit dengan format 58 mm.",
                (true, _) => ", memakai format 80 mm."
            };
        }
    }

    private string? PrinterTerpilih => Printer is null
        ? pengaturan.Pilihan.Printer
        : Printer.FirstOrDefault(p => p.Terpilih)?.Nilai;

    public Task BukaAsync(bool bisaUbahPpn)
    {
        var pilihan = pengaturan.Pilihan;
        BisaUbahPpn = bisaUbahPpn;
        PungutPpn = pilihan.PungutPpn;
        Tarif = Format.Angka(pilihan.TarifPpn);
        Alamat = pilihan.Alamat ?? "";
        Telepon = pilihan.Telepon ?? "";
        Npwp = pilihan.Npwp ?? "";
        foreach (var k in Kertas) k.Terpilih = k.Nilai == pilihan.Kertas;
        _lebarCetak = null;
        Pesan = null;
        Terbuka = true;
        return MuatPrinterAsync(pilihan.Printer);
    }

    private async Task MuatPrinterAsync(string? terpilih)
    {
        Printer = null;
        try
        {
            var nama = await printer.DaftarAsync();
            var daftar = nama.Select(n => new PilihanFilter<string>(n, n, n == terpilih)).ToList();
            if (terpilih is not null && !nama.Contains(terpilih))
                daftar.Insert(0, new PilihanFilter<string>(terpilih + " (tidak ditemukan)", terpilih, true));
            Printer = daftar;
            await BacaLebarAsync();
        }
        catch (PrinterException)
        {
            Tampilkan("Daftar printer Windows tidak bisa dibaca.", galat: true);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PilihPrinterAsync(PilihanFilter<string> pilihan)
    {
        foreach (var p in Printer!) p.Terpilih = p == pilihan;
        Pesan = null;
        return BacaLebarAsync();
    }

    [RelayCommand]
    private void PilihKertas(PilihanFilter<UkuranKertas> pilihan)
    {
        foreach (var k in Kertas) k.Terpilih = k == pilihan;
        OnPropertyChanged(nameof(KeteranganKertas));
    }

    private async Task BacaLebarAsync()
    {
        var nama = PrinterTerpilih;
        double? lebar = null;
        try
        {
            if (nama is not null) lebar = await printer.LebarCetakAsync(nama);
        }
        catch (PrinterException)
        {
            // Keterangan ukuran hanya bantuan; galat yang sebenarnya muncul saat mencetak.
        }
        if (nama != PrinterTerpilih) return; // Sudah pindah ke printer lain.
        _lebarCetak = lebar;
        OnPropertyChanged(nameof(KeteranganKertas));
    }

    [RelayCommand]
    private async Task CetakTesAsync()
    {
        if (PrinterTerpilih is not { } nama)
        {
            Tampilkan("Pilih printer dulu.", galat: true);
            return;
        }
        Pesan = null;
        try
        {
            await printer.CetakAsync(nama, KertasTerpilih, new Struk(
                "GRANDEX", "Tes printer", "TES", Waktu.Label(DateTimeOffset.UtcNow), "-", null,
                [new BarisStruk("Contoh barang", "1 pcs", "10.000", "10.000")],
                [("Subtotal", "Rp 10.000")], "Rp 10.000", [("Tunai", "Rp 10.000"), ("Kembalian", "Rp 0")],
                10_000, StatusBayar.Lunas));
            Tampilkan($"Struk tes dikirim ke {nama}.", galat: false);
        }
        catch (PrinterException e)
        {
            Tampilkan(e.Message, galat: true);
        }
    }

    [RelayCommand]
    private void Simpan()
    {
        var pilihan = pengaturan.Pilihan with
        {
            Printer = PrinterTerpilih, Kertas = KertasTerpilih,
            Alamat = Isian(Alamat), Telepon = Isian(Telepon), Npwp = Isian(Npwp),
        };
        if (BisaUbahPpn)
        {
            // Kalau PPN dimatikan, isian tarif yang keliru tidak perlu menghalangi; tarif lama dipertahankan.
            if (BacaTarif() is { } tarif) pilihan = pilihan with { TarifPpn = tarif };
            else if (PungutPpn)
            {
                Tampilkan("Tarif PPN harus lebih dari 0 sampai 100, paling banyak dua angka desimal.", galat: true);
                return;
            }
            pilihan = pilihan with { PungutPpn = PungutPpn };
        }

        var tersimpan = pengaturan.Simpan(pilihan);
        Disimpan?.Invoke();
        if (tersimpan) Tutup();
        else Tampilkan("Berkas pengaturan gagal ditulis. Pilihan ini hanya berlaku sampai aplikasi ditutup.", galat: true);
    }

    [RelayCommand]
    public void Tutup() => Terbuka = false;

    private decimal? BacaTarif() =>
        decimal.TryParse(Tarif.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var tarif)
        && PilihanKasir.TarifSah(tarif)
            ? tarif
            : null;

    private static string? Isian(string teks) => teks.Trim() is { Length: > 0 } t ? t : null;

    private void Tampilkan(string pesan, bool galat)
    {
        PesanGalat = galat;
        Pesan = pesan;
    }
}
