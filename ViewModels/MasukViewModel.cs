using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

/// <summary>Satu baris pilihan: wewenang atau ruang.</summary>
public record PilihanMasuk(string Judul, string Keterangan, object Nilai);

/// <summary>Masuk → pilih wewenang → pilih ruang. Langkah yang pilihannya cuma satu dilewati.</summary>
public partial class MasukViewModel(SesiKasir sesi, RuangApi ruangApi) : ObservableObject
{
    /// <summary>Aplikasi ini khusus kasir; role lain, termasuk SUPERADMIN, ditolak.</summary>
    private const string RoleKasir = "CASHIER";

    public event Action? Selesai;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MasukCommand))]
    private string _username = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MasukCommand))]
    private string _password = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaPesan))]
    private string? _pesan;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LabelMasuk), nameof(BisaMemilih))]
    private bool _sibuk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAkun), nameof(IsPilih))]
    private IReadOnlyList<PilihanMasuk>? _pilihan;

    [ObservableProperty]
    private string _judulPilihan = "";

    [ObservableProperty]
    private string _keteranganPilihan = "";

    public bool AdaPesan => Pesan is not null;
    public bool IsAkun => Pilihan is null;
    public bool IsPilih => Pilihan is not null;
    public bool BisaMemilih => !Sibuk;
    public string LabelMasuk => Sibuk ? "Sebentar…" : "Masuk";

    public void Mulai(string? pesan)
    {
        Password = "";
        Pilihan = null;
        Pesan = pesan;
    }

    private bool BisaMasuk() => Username.Trim().Length > 0 && Password.Length > 0;

    [RelayCommand(CanExecute = nameof(BisaMasuk))]
    private Task MasukAsync() => JalankanAsync(async () =>
    {
        var hasil = await sesi.MasukAsync(Username.Trim(), Password);
        Password = "";

        var grants = hasil.Grants.Where(g => g.Role == RoleKasir).ToList();
        if (grants.Count == 0)
        {
            await sesi.KeluarAsync();
            throw new ApiException("Aplikasi ini khusus kasir. Akun ini tidak punya wewenang kasir.");
        }

        if (hasil.Aktif?.Role == RoleKasir)
            await LanjutRuangAsync();
        else if (grants.Count == 1)
            await PakaiGrantAsync(grants[0]);
        else
            Tampilkan($"Hai {hasil.User.NamaLengkap ?? hasil.User.Username}, jaga kasir di mana?",
                "Pilih satu unit kerja untuk dipakai sekarang.",
                grants.Select(g => new PilihanMasuk(g.NamaUnitKerja ?? "Semua unit kerja", "Kasir", g)));
    });

    /// <summary>Lanjutkan sesi tersimpan tanpa mengetik kredensial, lalu kembali ke ruang yang terakhir dijaga.</summary>
    [RelayCommand]
    private Task PulihkanAsync() => JalankanAsync(async () =>
    {
        Pesan = "Melanjutkan sesi sebelumnya…";
        LoginResult? hasil;
        try
        {
            hasil = await sesi.PulihkanAsync();
        }
        catch (ApiException e)
        {
            throw new ApiException(
                "Sesi sebelumnya belum bisa dilanjutkan: " + e.Message + " Masuk lagi, atau buka ulang aplikasi nanti.");
        }
        Pesan = null;
        if (hasil is null) return;

        Username = hasil.User.Username;
        if (hasil.Aktif?.Role != RoleKasir)
        {
            // Wewenang kasirnya dicabut sejak sesi disimpan.
            await sesi.KeluarAsync();
            throw new ApiException("Wewenang kasir akun ini sudah tidak berlaku. Masuk lagi.");
        }

        var tersimpan = sesi.Ruang;
        var ruang = await ruangApi.AmbilAktifAsync();
        if (tersimpan is not null && ruang.FirstOrDefault(r => r.Id == tersimpan.Id) is { } sama) PakaiRuang(sama);
        else PilihRuang(ruang);
    });

    [RelayCommand]
    private Task PilihAsync(PilihanMasuk pilihan) => JalankanAsync(async () =>
    {
        if (pilihan.Nilai is Grant grant) await PakaiGrantAsync(grant);
        else PakaiRuang((Ruang)pilihan.Nilai);
    });

    [RelayCommand]
    private async Task KembaliAsync()
    {
        Mulai(null);
        await sesi.KeluarAsync();
    }

    private async Task PakaiGrantAsync(Grant grant)
    {
        await sesi.PilihKonteksAsync(grant.IdUserRole);
        await LanjutRuangAsync();
    }

    private async Task LanjutRuangAsync() => PilihRuang(await ruangApi.AmbilAktifAsync());

    private void PilihRuang(IReadOnlyList<Ruang> ruang)
    {
        if (ruang.Count == 0) throw new ApiException("Belum ada ruang aktif di unit kerja ini. Hubungi admin.");
        if (ruang.Count == 1) PakaiRuang(ruang[0]);
        else
            Tampilkan("Kamu jaga di ruang mana?", "Stok dan penjualan dicatat di ruang ini.",
                ruang.Select(r => new PilihanMasuk(r.NamaRuang, r.NamaUnitKerja, r)));
    }

    private void PakaiRuang(Ruang ruang)
    {
        sesi.Ruang = ruang;
        Selesai?.Invoke();
    }

    private void Tampilkan(string judul, string keterangan, IEnumerable<PilihanMasuk> pilihan)
    {
        JudulPilihan = judul;
        KeteranganPilihan = keterangan;
        Pilihan = [.. pilihan];
    }

    private async Task JalankanAsync(Func<Task> aksi)
    {
        if (Sibuk) return;
        Sibuk = true;
        Pesan = null;
        try
        {
            await aksi();
        }
        catch (ApiException e)
        {
            Pesan = e.Message == "username or password is wrong" ? "Username atau sandi salah." : e.Message;
        }
        finally
        {
            Sibuk = false;
        }
    }
}
