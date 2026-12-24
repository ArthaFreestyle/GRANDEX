using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

/// <summary>Satu chip filter yang bisa terpilih.</summary>
public partial class PilihanFilter<T>(string label, T nilai, bool terpilih = false) : ObservableObject
{
    public string Label => label;
    public T Nilai => nilai;

    [ObservableProperty]
    private bool _terpilih = terpilih;
}

/// <summary>Riwayat penjualan di ruang yang sedang dijaga. Tampil di atas layar kasir, keranjang tidak terganggu.</summary>
public partial class RiwayatViewModel(
    RiwayatApi api, SesiKasir sesi, PengaturanKasir pengaturan, IPrinterStruk printer, IInvoicePdf invoice)
    : ObservableObject
{
    private CancellationTokenSource _muat = new();
    private CancellationTokenSource _buka = new();
    private int _halaman;

    /// <summary>Nilai = jumlah hari termasuk hari ini; null = semua tanggal.</summary>
    public IReadOnlyList<PilihanFilter<int?>> Periode { get; } =
        [new("Hari ini", 1, true), new("7 hari", 7), new("30 hari", 30), new("Semua", null)];

    public IReadOnlyList<PilihanFilter<string>> Status { get; } =
        [new("Selesai", "POSTED", true), new("Dibatalkan", "BATAL")];

    /// <summary>Server belum membedakan QRIS dari tunai, jadi keduanya satu pilihan.</summary>
    public IReadOnlyList<PilihanFilter<string?>> Pembayaran { get; } =
        [new("Semua pembayaran", null, true), new("Tunai & QRIS", "TUNAI"), new("BON", "KREDIT")];

    public IReadOnlyList<PilihanFilter<string?>> StatusBayar { get; } =
        [new("Semua BON", null, true), new("Belum dibayar", "BELUM"), new("Dibayar sebagian", "SEBAGIAN"), new("Lunas", "LUNAS")];

    /// <summary>Hanya BON yang bisa belum lunas, dan nota batal tidak lagi ditagih.</summary>
    public bool TampilStatusBayar => Terpakai(Pembayaran) == "KREDIT" && Terpakai(Status) == "POSTED";

    public ObservableCollection<NotaRiwayatViewModel> Nota { get; } = [];
    public string? NamaRuang => sesi.Ruang?.NamaRuang;

    [ObservableProperty]
    private bool _terbuka;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MencariSemuaTanggal))]
    private string _cari = "";

    public bool MencariSemuaTanggal => Cari.Trim().Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Kosong), nameof(AdaLagi))]
    private bool _memuat;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalat), nameof(Kosong), nameof(AdaLagi))]
    private string? _galat;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaLagi), nameof(JumlahLabel))]
    private long _jumlah;

    public bool AdaGalat => Galat is not null;
    public bool Kosong => !Memuat && !AdaGalat && Nota.Count == 0;
    public bool AdaLagi => !Memuat && !AdaGalat && Nota.Count < Jumlah;
    public string JumlahLabel => $"{Format.Angka(Jumlah)} nota";

    // ---------- Buka & tutup ----------

    [RelayCommand]
    private Task BukaAsync()
    {
        Cari = "";
        Pilih(Periode, Periode[0]);
        Pilih(Status, Status[0]);
        Pilih(Pembayaran, Pembayaran[0]);
        SesuaikanStatusBayar();
        OnPropertyChanged(nameof(NamaRuang));
        Terbuka = true;
        return MuatAsync();
    }

    [RelayCommand]
    public void Tutup()
    {
        Terbuka = false;
        _muat.Cancel();
        _buka.Cancel();
    }

    // ---------- Daftar ----------

    partial void OnCariChanged(string value)
    {
        if (Terbuka) _ = MuatAsync(jeda: 300);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PilihPeriodeAsync(PilihanFilter<int?> pilihan)
    {
        Pilih(Periode, pilihan);
        return MuatAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PilihStatusAsync(PilihanFilter<string> pilihan)
    {
        Pilih(Status, pilihan);
        SesuaikanStatusBayar();
        return MuatAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PilihPembayaranAsync(PilihanFilter<string?> pilihan)
    {
        Pilih(Pembayaran, pilihan);
        SesuaikanStatusBayar();
        return MuatAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task PilihStatusBayarAsync(PilihanFilter<string?> pilihan)
    {
        Pilih(StatusBayar, pilihan);
        return MuatAsync();
    }

    /// <summary>Pilihan yang sedang disembunyikan tidak boleh diam-diam tetap menyaring daftar.</summary>
    private void SesuaikanStatusBayar()
    {
        if (!TampilStatusBayar) Pilih(StatusBayar, StatusBayar[0]);
        OnPropertyChanged(nameof(TampilStatusBayar));
    }

    private static T Terpakai<T>(IEnumerable<PilihanFilter<T>> semua) => semua.First(p => p.Terpilih).Nilai;

    private static void Pilih<T>(IEnumerable<PilihanFilter<T>> semua, PilihanFilter<T> pilihan)
    {
        foreach (var p in semua) p.Terpilih = p == pilihan;
    }

    [RelayCommand]
    private Task CobaLagiAsync() => MuatAsync(lanjut: Nota.Count > 0);

    [RelayCommand]
    private Task MuatLagiAsync() => MuatAsync(lanjut: true);

    private async Task MuatAsync(bool lanjut = false, int jeda = 0)
    {
        // Hanya permintaan terakhir yang boleh mengisi daftar.
        _muat.Cancel();
        var ct = (_muat = new CancellationTokenSource()).Token;

        if (!lanjut)
        {
            Nota.Clear();
            Jumlah = 0;
            _halaman = 0;
            TutupNota();
        }
        Galat = null;
        Memuat = true;
        try
        {
            if (jeda > 0) await Task.Delay(jeda, ct);
            var hasil = await api.AmbilAsync(SusunFilter(), _halaman + 1, ct);
            if (ct.IsCancellationRequested) return;

            _halaman++;
            // Nota baru yang masuk di antara dua halaman menggeser isi halaman berikutnya.
            var sudahAda = Nota.Select(n => n.Id).ToHashSet();
            foreach (var nota in hasil.Data.Where(n => sudahAda.Add(n.Id))) Nota.Add(new NotaRiwayatViewModel(nota));
            Jumlah = _halaman >= (hasil.Paging?.TotalPage ?? 0) ? Nota.Count : hasil.Paging!.TotalItem;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ApiException e)
        {
            if (ct.IsCancellationRequested) return;
            Galat = e.Message;
        }
        Memuat = false;
    }

    private FilterRiwayat SusunFilter()
    {
        var ruang = sesi.Ruang ?? throw new InvalidOperationException("Ruang belum dipilih");
        // Orang yang mencari nomor nota biasanya tidak ingat tanggalnya, jadi periode diabaikan.
        var hari = MencariSemuaTanggal ? null : Terpakai(Periode);
        var hariIni = Waktu.HariIni;
        return new FilterRiwayat(ruang.Id, Terpakai(Status), Cari.Trim(),
            hari is { } n ? hariIni.AddDays(1 - n) : null, hari is null ? null : hariIni,
            Terpakai(Pembayaran), Terpakai(StatusBayar));
    }

    // ---------- Isi nota ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BelumPilih))]
    private NotaRiwayatViewModel? _terpilih;

    /// <summary>Nota terpilih lengkap dengan barangnya; null selama dimuat.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaIsi), nameof(BisaCetak))]
    [NotifyCanExecuteChangedFor(nameof(CetakStrukCommand), nameof(SimpanInvoiceCommand))]
    private NotaRiwayatViewModel? _isi;

    /// <summary>Hasil cetak ulang atau simpan invoice terakhir untuk nota yang sedang dibuka.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaStatusCetak))]
    private string? _statusCetak;

    [ObservableProperty]
    private bool _statusCetakGalat;

    public bool AdaStatusCetak => StatusCetak is not null;

    /// <summary>Nota yang dibatalkan tidak dicetak ulang, supaya tidak beredar sebagai bukti bayar.</summary>
    public bool BisaCetak => Isi is { Dibatalkan: false };

    [ObservableProperty]
    private bool _memuatIsi;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatIsi))]
    private string? _galatIsi;

    public bool BelumPilih => Terpilih is null;
    public bool AdaIsi => Isi is not null;
    public bool AdaGalatIsi => GalatIsi is not null;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task BukaNotaAsync(NotaRiwayatViewModel? nota)
    {
        if (nota is null) return;
        TutupNota();
        var ct = (_buka = new CancellationTokenSource()).Token;
        Terpilih = nota;
        nota.Terpilih = true;
        MemuatIsi = true;
        try
        {
            var isi = await api.AmbilSatuAsync(nota.Id, ct);
            if (ct.IsCancellationRequested) return;
            Isi = new NotaRiwayatViewModel(isi);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ApiException e)
        {
            if (ct.IsCancellationRequested) return;
            GalatIsi = e.Message;
        }
        MemuatIsi = false;
    }

    // ---------- Cetak ulang ----------

    [RelayCommand(CanExecute = nameof(BisaCetak))]
    private async Task CetakStrukAsync()
    {
        if (Isi is not { } nota) return;
        if (pengaturan.Pilihan.Printer is not { } nama)
        {
            TampilkanStatus("Printer struk belum dipilih. Pilih dulu lewat Pengaturan di layar kasir.", galat: true);
            return;
        }
        TampilkanStatus("Mencetak…", galat: false);
        try
        {
            await printer.CetakAsync(nama, pengaturan.Pilihan.Kertas, SusunStruk(nota));
            if (Isi == nota) TampilkanStatus("Salinan struk dikirim ke " + nama, galat: false);
        }
        catch (PrinterException e)
        {
            if (Isi == nota) TampilkanStatus(e.Message, galat: true);
        }
    }

    [RelayCommand(CanExecute = nameof(BisaCetak))]
    private async Task SimpanInvoiceAsync()
    {
        if (Isi is not { } nota) return;
        TampilkanStatus("Menyimpan invoice…", galat: false);
        try
        {
            var hasil = await invoice.SimpanAsync(SusunStruk(nota));
            if (Isi == nota) TampilkanStatus(PesanInvoice(hasil), galat: false);
        }
        catch (InvoiceException e)
        {
            if (Isi == nota) TampilkanStatus(e.Message, galat: true);
        }
    }

    internal static string PesanInvoice(InvoiceTersimpan hasil) => hasil.Dibuka
        ? "Invoice disimpan: " + System.IO.Path.GetFileName(hasil.Berkas)
        : $"Invoice disimpan di {hasil.Berkas}, tapi belum ada aplikasi untuk membuka PDF.";

    private Struk SusunStruk(NotaRiwayatViewModel nota)
    {
        var ruang = sesi.Ruang ?? throw new InvalidOperationException("Ruang belum dipilih");
        return nota.KeStruk(ruang.NamaUnitKerja, ruang.NamaRuang);
    }

    private void TampilkanStatus(string pesan, bool galat)
    {
        StatusCetakGalat = galat;
        StatusCetak = pesan;
    }

    private void TutupNota()
    {
        _buka.Cancel();
        StatusCetak = null;
        if (Terpilih is { } lama) lama.Terpilih = false;
        Terpilih = null;
        Isi = null;
        GalatIsi = null;
        MemuatIsi = false;
    }
}
