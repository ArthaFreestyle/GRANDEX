using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

/// <summary>Satu nota BON yang masih terbuka, dengan bagian uang yang dialokasikan ke sana.</summary>
public partial class BarisPelunasan(PiutangPelanggan nota, Action berubah) : ObservableObject
{
    public long IdPenjualan => nota.IdPenjualan;
    public string Nomor => nota.Nomor;
    public decimal Sisa { get; } = ErpHttp.Desimal(nota.SisaPiutang);
    public decimal Total { get; } = ErpHttp.Desimal(nota.Total);

    public string Keterangan => (nota.Tanggal is { } t ? Waktu.Label(t) + " · " : "") +
        (Sisa < Total ? $"sisa {Format.Rupiah(Sisa)} dari {Format.Rupiah(Total)}" : $"tagihan {Format.Rupiah(Sisa)}");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Lunas))]
    private string _alokasi = "";

    /// <summary>null kalau isian bukan angka.</summary>
    public decimal? NilaiAlokasi => Format.Baca(Alokasi);

    public bool Lunas => NilaiAlokasi is { } n && n > 0 && n == Sisa;

    partial void OnAlokasiChanged(string value) => berubah();

    [RelayCommand]
    private void Lunasi() => Alokasi = Format.Angka(Sisa);
}

/// <summary>Draft pelunasan yang menunggu disahkan SUPERADMIN.</summary>
public record DraftPelunasan(Penerimaan Penerimaan)
{
    public string Nomor => Penerimaan.Nomor;
    public string Keterangan =>
        $"{Waktu.Label(Penerimaan.CreatedAt ?? Penerimaan.Tanggal)} · {Penerimaan.Metode.ToLowerInvariant()} · " +
        $"dialokasikan {Format.Rupiah(ErpHttp.Desimal(Penerimaan.JumlahDialokasikan))}";
    public string Jumlah => Format.Rupiah(ErpHttp.Desimal(Penerimaan.Jumlah));

    /// <summary>Giro diterima dan dicairkan bagian keuangan, bukan kasir.</summary>
    public bool BisaCetak => Penerimaan.Metode != "GIRO";
}

/// <summary>
/// Kasir menerima uang pelunasan BON dan menyiapkan draftnya. Piutang baru berkurang setelah
/// SUPERADMIN memposting draft itu, jadi layar ini tidak pernah menyebut nota "lunas".
/// </summary>
public partial class PelunasanViewModel(
    IPelangganApi pelangganApi, IPenerimaanApi penerimaanApi, SesiKasir sesi, PengaturanKasir pengaturan,
    IPrinterStruk printer) : ObservableObject
{
    private CancellationTokenSource _cari = new();
    private CancellationTokenSource _muat = new();

    // ---------- Buka & tutup ----------

    [ObservableProperty]
    private bool _terbuka;

    [RelayCommand]
    private Task BukaAsync()
    {
        GantiPelanggan(null);
        TutupSukses();
        CariPelanggan = "";
        Terbuka = true;
        return MuatPelangganAsync();
    }

    [RelayCommand]
    public void Tutup()
    {
        Terbuka = false;
        _cari.Cancel();
        _muat.Cancel();
    }

    // ---------- Pelanggan ----------

    public ObservableCollection<PilihanFilter<Pelanggan>> DaftarPelanggan { get; } = [];

    [ObservableProperty]
    private string _cariPelanggan = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PelangganKosong))]
    private bool _memuatPelanggan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatPelanggan), nameof(PelangganKosong))]
    private string? _galatPelanggan;

    public bool AdaGalatPelanggan => GalatPelanggan is not null;
    public bool PelangganKosong => !MemuatPelanggan && !AdaGalatPelanggan && DaftarPelanggan.Count == 0;

    partial void OnCariPelangganChanged(string value)
    {
        if (Terbuka) _ = MuatPelangganAsync(jeda: 300);
    }

    [RelayCommand]
    private Task CobaLagiPelangganAsync() => MuatPelangganAsync();

    private async Task MuatPelangganAsync(int jeda = 0)
    {
        _cari.Cancel();
        var ct = (_cari = new CancellationTokenSource()).Token;
        GalatPelanggan = null;
        MemuatPelanggan = true;
        try
        {
            if (jeda > 0) await Task.Delay(jeda, ct);
            var hasil = await pelangganApi.CariAsync(CariPelanggan.Trim(), ct);
            if (ct.IsCancellationRequested) return;
            DaftarPelanggan.Clear();
            foreach (var p in hasil)
                DaftarPelanggan.Add(new PilihanFilter<Pelanggan>(Label(p), p, p.Id == Pelanggan?.Id));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ApiException e)
        {
            if (ct.IsCancellationRequested) return;
            GalatPelanggan = e.Message;
        }
        MemuatPelanggan = false;
    }

    private static string Label(Pelanggan p) => p.Kode is { Length: > 0 } kode ? $"{p.Nama} · {kode}" : p.Nama;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaPelanggan), nameof(BelumPilih), nameof(NamaPelanggan))]
    private Pelanggan? _pelanggan;

    public bool AdaPelanggan => Pelanggan is not null;
    public bool BelumPilih => Pelanggan is null;
    public string NamaPelanggan => Pelanggan is { } p ? Label(p) : "";

    [RelayCommand]
    private Task PilihPelangganAsync(PilihanFilter<Pelanggan> pilihan)
    {
        foreach (var p in DaftarPelanggan) p.Terpilih = p == pilihan;
        GantiPelanggan(pilihan.Nilai);
        return MuatTagihanAsync();
    }

    private void GantiPelanggan(Pelanggan? pelanggan)
    {
        _muat.Cancel();
        Pelanggan = pelanggan;
        Nota.Clear();
        Draft.Clear();
        GalatTagihan = null;
        MemuatTagihan = false;
        Jumlah = "";
        NoReferensi = "";
        Keterangan = "";
        PilihMetode(Metode[0]);
        GalatSimpan = null;
        StatusKuitansi = null;
        Hitung();
    }

    // ---------- Tagihan terbuka dan draft yang sudah ada ----------

    public ObservableCollection<BarisPelunasan> Nota { get; } = [];
    public ObservableCollection<DraftPelunasan> Draft { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TanpaTagihan), nameof(BisaIsi))]
    private bool _memuatTagihan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatTagihan), nameof(TanpaTagihan), nameof(BisaIsi))]
    private string? _galatTagihan;

    public bool AdaGalatTagihan => GalatTagihan is not null;
    public bool TanpaTagihan => AdaPelanggan && !MemuatTagihan && !AdaGalatTagihan && Nota.Count == 0;
    public bool BisaIsi => AdaPelanggan && !MemuatTagihan && !AdaGalatTagihan && Nota.Count > 0;
    public bool AdaDraft => Draft.Count > 0;
    public string PiutangLabel => $"{Nota.Count} nota · piutang {Format.Rupiah(Nota.Sum(n => n.Sisa))}";

    [RelayCommand]
    private Task CobaLagiTagihanAsync() => MuatTagihanAsync();

    private async Task MuatTagihanAsync()
    {
        if (Pelanggan is not { } pelanggan) return;
        _muat.Cancel();
        var ct = (_muat = new CancellationTokenSource()).Token;
        GalatTagihan = null;
        MemuatTagihan = true;
        Nota.Clear();
        Draft.Clear();
        Hitung();
        try
        {
            var tagihan = pelangganApi.NotaTerbukaAsync(pelanggan.Id, ct);
            var draft = penerimaanApi.DraftAsync(pelanggan.Id, ct);
            var nota = await tagihan;
            var menunggu = await draft;
            if (ct.IsCancellationRequested) return;
            foreach (var n in nota.Where(n => ErpHttp.Desimal(n.SisaPiutang) > 0)) Nota.Add(new BarisPelunasan(n, Hitung));
            foreach (var d in menunggu) Draft.Add(new DraftPelunasan(d));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ApiException e)
        {
            if (ct.IsCancellationRequested) return;
            GalatTagihan = e.Message;
        }
        MemuatTagihan = false;
        BagiUlang();
    }

    // ---------- Isian pembayaran ----------

    /// <summary>GIRO tidak di sini: jatuh tempo dan pencairannya urusan keuangan.</summary>
    public IReadOnlyList<PilihanFilter<string>> Metode { get; } =
        [new("Tunai", "TUNAI", true), new("Transfer", "TRANSFER")];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransfer))]
    private string _metodeTerpilih = "TUNAI";

    public bool IsTransfer => MetodeTerpilih == "TRANSFER";

    [RelayCommand]
    private void PilihMetode(PilihanFilter<string> pilihan)
    {
        foreach (var m in Metode) m.Terpilih = m == pilihan;
        MetodeTerpilih = pilihan.Nilai;
        Hitung();
    }

    [ObservableProperty]
    private string _jumlah = "";

    [ObservableProperty]
    private string _noReferensi = "";

    [ObservableProperty]
    private string _keterangan = "";

    /// <summary>Uang yang diketik langsung dibagi ke nota terlama; kasir masih bisa mengubah per nota.</summary>
    partial void OnJumlahChanged(string value) => BagiUlang();

    partial void OnNoReferensiChanged(string value) => Hitung();

    [RelayCommand]
    private void BagiOtomatis() => BagiUlang();

    [RelayCommand]
    private void LunasiSemua() => Jumlah = Format.Angka(Nota.Sum(n => n.Sisa));

    private bool _membagi;

    private void BagiUlang()
    {
        var jumlah = Format.Baca(Jumlah) ?? 0;
        var bagian = AlokasiPelunasan.BagiUrut(jumlah, [.. Nota.Select(n => n.Sisa)]);
        _membagi = true;
        for (var i = 0; i < Nota.Count; i++) Nota[i].Alokasi = bagian[i] > 0 ? Format.Angka(bagian[i]) : "";
        _membagi = false;
        Hitung();
    }

    // ---------- Ringkasan ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaPeringatan))]
    private string? _peringatan;

    [ObservableProperty]
    private string _dialokasikanLabel = "Rp 0";

    [ObservableProperty]
    private string _titipanLabel = "Rp 0";

    [ObservableProperty]
    private bool _adaTitipan;

    public bool AdaPeringatan => Peringatan is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SimpanCommand))]
    private bool _bisaSimpan;

    private void Hitung()
    {
        if (_membagi) return;
        OnPropertyChanged(nameof(TanpaTagihan));
        OnPropertyChanged(nameof(BisaIsi));
        OnPropertyChanged(nameof(AdaDraft));
        OnPropertyChanged(nameof(PiutangLabel));

        var jumlah = Format.Baca(Jumlah);
        var alokasi = Nota.Select(n => n.NilaiAlokasi).ToList();
        string? galat = Jumlah.Trim().Length == 0 ? null
            : jumlah is null ? "Uang diterima harus berupa angka."
            : alokasi.Any(a => a is null) ? "Alokasi harus berupa angka."
            : AlokasiPelunasan.Periksa(jumlah.Value,
                [.. Nota.Select(n => (n.Nomor, n.NilaiAlokasi!.Value, n.Sisa))]);
        if (galat is null && jumlah > 0 && IsTransfer && NoReferensi.Trim().Length == 0)
            galat = "Isi nomor referensi transfer.";
        Peringatan = galat;

        var total = alokasi.Sum(a => a ?? 0);
        DialokasikanLabel = Format.Rupiah(total);
        var titipan = (jumlah ?? 0) - total;
        TitipanLabel = Format.Rupiah(Math.Max(0, titipan));
        AdaTitipan = galat is null && titipan > 0;
        BisaSimpan = BisaIsi && !Menyimpan && galat is null && jumlah > 0;
    }

    // ---------- Simpan draft ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalatSimpan))]
    private string? _galatSimpan;

    public bool AdaGalatSimpan => GalatSimpan is not null;

    [ObservableProperty]
    private bool _menyimpan;

    /// <summary>Nomor draft terakhir yang berhasil disimpan; null kalau belum ada.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaSukses))]
    private string? _sukses;

    public bool AdaSukses => Sukses is not null;

    [RelayCommand(CanExecute = nameof(BisaSimpan))]
    private async Task SimpanAsync()
    {
        if (Pelanggan is not { } pelanggan || Format.Baca(Jumlah) is not { } jumlah) return;
        var permintaan = new PenerimaanBaru(
            pelanggan.Id, Waktu.HariIni.ToString("yyyy-MM-dd"), MetodeTerpilih,
            NoReferensi.Trim() is { Length: > 0 } r ? r : null, ErpHttp.Desimal(jumlah),
            Keterangan.Trim() is { Length: > 0 } k ? k : null,
            [.. Nota.Where(n => n.NilaiAlokasi > 0)
                .Select(n => new AlokasiInput(n.IdPenjualan, ErpHttp.Desimal(n.NilaiAlokasi!.Value)))]);

        Menyimpan = true;
        GalatSimpan = null;
        Hitung();
        try
        {
            var draft = await penerimaanApi.BuatDraftAsync(permintaan);
            if (Pelanggan?.Id != pelanggan.Id) return;
            Sukses = $"Draft {draft.Nomor} sebesar {Format.Rupiah(jumlah)} untuk {Label(pelanggan)} tersimpan. " +
                     "Piutang berkurang setelah disahkan SUPERADMIN.";
            _draftSukses = draft;
            GantiPelanggan(null);
            foreach (var p in DaftarPelanggan) p.Terpilih = false;
        }
        catch (ApiException e)
        {
            if (Pelanggan?.Id != pelanggan.Id) return;
            // POST tidak aman diulang: kalau jawabannya hilang, draftnya mungkin sudah ada di server.
            GalatSimpan = e.TidakPasti
                ? "Koneksi terputus, jadi draft ini mungkin sudah tersimpan. Periksa daftar draft di bawah " +
                  "sebelum menyimpan lagi."
                : e.Message;
            if (e.TidakPasti) _ = MuatDraftAsync(pelanggan.Id);
        }
        finally
        {
            Menyimpan = false;
            Hitung();
        }
    }

    private async Task MuatDraftAsync(long idPelanggan)
    {
        try
        {
            var draft = await penerimaanApi.DraftAsync(idPelanggan, _muat.Token);
            if (Pelanggan?.Id != idPelanggan) return;
            Draft.Clear();
            foreach (var d in draft) Draft.Add(new DraftPelunasan(d));
            Hitung();
        }
        catch (Exception e) when (e is ApiException or OperationCanceledException)
        {
            // Pesan galat simpan sudah meminta kasir memeriksa; daftar lama dibiarkan.
        }
    }

    private void TutupSukses()
    {
        Sukses = null;
        _draftSukses = null;
    }

    // ---------- Kuitansi ----------

    private Penerimaan? _draftSukses;

    /// <summary>Hasil cetak kuitansi terakhir di layar ini.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaStatusKuitansi))]
    private string? _statusKuitansi;

    [ObservableProperty]
    private bool _statusKuitansiGalat;

    public bool AdaStatusKuitansi => StatusKuitansi is not null;

    /// <param name="draft">null berarti draft yang baru saja disimpan.</param>
    [RelayCommand]
    private async Task CetakKuitansiAsync(DraftPelunasan? draft)
    {
        if ((draft?.Penerimaan ?? (BelumPilih ? _draftSukses : null)) is not { } penerimaan) return;
        if (pengaturan.Pilihan.Printer is not { } nama)
        {
            TampilkanStatus("Printer struk belum dipilih. Pilih dulu lewat Pengaturan di layar kasir.", galat: true);
            return;
        }
        TampilkanStatus("Mencetak…", galat: false);
        try
        {
            // Isinya diambil ulang: daftar draft tidak membawa alokasi, dan draftnya bisa sudah disahkan atau dibatalkan.
            var isi = await penerimaanApi.AmbilSatuAsync(penerimaan.Id);
            if (isi.Status == "BATAL")
            {
                TampilkanStatus($"{isi.Nomor} sudah dibatalkan, jadi kuitansinya tidak dicetak.", galat: true);
                return;
            }
            var ruang = sesi.Ruang ?? throw new InvalidOperationException("Ruang belum dipilih");
            await printer.CetakKuitansiAsync(nama, pengaturan.Pilihan.Kertas, SusunKuitansi(isi, ruang, sesi.User));
            TampilkanStatus($"Kuitansi {isi.Nomor} dikirim ke {nama}", galat: false);
        }
        catch (Exception e) when (e is ApiException or PrinterException)
        {
            TampilkanStatus($"Kuitansi {penerimaan.Nomor} belum tercetak. {e.Message}", galat: true);
        }
    }

    internal static Kuitansi SusunKuitansi(Penerimaan p, Ruang ruang, User? kasir)
    {
        var titipan = ErpHttp.Desimal(p.SisaBelumDialokasikan);
        return new Kuitansi(
            ruang.NamaUnitKerja, ruang.NamaRuang, p.Nomor, Waktu.Label(p.CreatedAt ?? p.Tanggal),
            // Server hanya menyimpan id pembuatnya; namanya diketahui kalau orang itu yang sedang masuk.
            kasir is not null && p.CreatedBy == kasir.Id ? kasir.NamaLengkap ?? kasir.Username : null,
            p.NamaPelanggan ?? "-",
            p.Metode switch { "TUNAI" => "Tunai", "TRANSFER" => "Transfer", var lain => lain },
            p.NoReferensi,
            [.. (p.Alokasi ?? []).Select(a => (a.NomorPenjualan, Format.Rupiah(ErpHttp.Desimal(a.Jumlah))))],
            titipan > 0 ? Format.Rupiah(titipan) : null,
            Format.Rupiah(ErpHttp.Desimal(p.Jumlah)),
            p.Status == "DRAFT" ? "Menunggu pengesahan. Piutang berkurang setelah disahkan." : null);
    }

    private void TampilkanStatus(string pesan, bool galat)
    {
        StatusKuitansiGalat = galat;
        StatusKuitansi = pesan;
    }
}
