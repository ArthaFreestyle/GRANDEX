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
public partial class RiwayatViewModel(RiwayatApi api, SesiKasir sesi) : ObservableObject
{
    private CancellationTokenSource _muat = new();
    private CancellationTokenSource _buka = new();
    private int _halaman;

    /// <summary>Nilai = jumlah hari termasuk hari ini; null = semua tanggal.</summary>
    public IReadOnlyList<PilihanFilter<int?>> Periode { get; } =
        [new("Hari ini", 1, true), new("7 hari", 7), new("30 hari", 30), new("Semua", null)];

    public IReadOnlyList<PilihanFilter<string>> Status { get; } =
        [new("Selesai", "POSTED", true), new("Dibatalkan", "BATAL")];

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
        return MuatAsync();
    }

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
        var hari = MencariSemuaTanggal ? null : Periode.First(p => p.Terpilih).Nilai;
        var hariIni = Waktu.HariIni;
        return new FilterRiwayat(ruang.Id, Status.First(s => s.Terpilih).Nilai, Cari.Trim(),
            hari is { } n ? hariIni.AddDays(1 - n) : null, hari is null ? null : hariIni);
    }

    // ---------- Isi nota ----------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BelumPilih))]
    private NotaRiwayatViewModel? _terpilih;

    /// <summary>Nota terpilih lengkap dengan barangnya; null selama dimuat.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaIsi))]
    private NotaRiwayatViewModel? _isi;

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

    private void TutupNota()
    {
        _buka.Cancel();
        if (Terpilih is { } lama) lama.Terpilih = false;
        Terpilih = null;
        Isi = null;
        GalatIsi = null;
        MemuatIsi = false;
    }
}
