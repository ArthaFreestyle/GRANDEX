using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.Tests;

internal sealed class SimpananMemori : ISimpananSesi
{
    public SesiTersimpan? Isi { get; set; }
    public SesiTersimpan? Baca() => Isi;
    public void Simpan(SesiTersimpan sesi) => Isi = sesi;
    public void Hapus() => Isi = null;
}

public class SesiKasirTests
{
    private static readonly DateTimeOffset Sekarang = new(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);
    private static readonly Ruang Gudang = new(4, "G1", "Gudang depan", "Toko Pusat");

    private static object Login(string refresh, bool aktif = true) => new
    {
        token = "akses-" + refresh,
        expires_at = Sekarang.AddMinutes(15),
        refresh_token = refresh,
        user = new { id = 1, username = "kasir1", nama_lengkap = "Kasir Satu" },
        grants = new[] { new { id_user_role = 8, role = "CASHIER", id_unit_kerja = 2, nama_unit_kerja = "Toko Pusat" } },
        aktif = aktif ? new { id_user_role = 8, role = "CASHIER", id_unit_kerja = 2 } : null,
    };

    private static (SesiKasir Sesi, ServerPalsu Server, SimpananMemori Simpanan) Buat(DateTimeOffset? jam = null)
    {
        var server = new ServerPalsu();
        var simpanan = new SimpananMemori();
        var sesi = new SesiKasir(new AuthApi(new ErpHttp(server)), simpanan) { Jam = () => jam ?? Sekarang };
        return (sesi, server, simpanan);
    }

    private static SesiTersimpan Tersimpan(DateTimeOffset berlakuSampai) =>
        new("rt-lama", 8, new User(1, "kasir1", "Kasir Satu"), Gudang, berlakuSampai);

    private static string? RefreshDikirim(ServerPalsu server) =>
        server.Diterima.Where(r => r.Path == "/api/v1/auth/refresh")
            .Select(r => JsonDocument.Parse(r.Body!).RootElement.GetProperty("refresh_token").GetString())
            .SingleOrDefault();

    [Fact]
    public async Task Masuk_MenyimpanSesiDelapanBelasJam_TanpaPassword()
    {
        var (sesi, server, simpanan) = Buat();
        server.Jawab = (_, _) => ServerPalsu.Json(Login("rt-1"));

        await sesi.MasukAsync("kasir1", "rahasia");
        sesi.Ruang = Gudang;

        var isi = Assert.IsType<SesiTersimpan>(simpanan.Isi);
        Assert.Equal("rt-1", isi.RefreshToken);
        Assert.Equal(Sekarang.AddHours(18), isi.BerlakuSampai);
        Assert.Equal(Gudang, isi.Ruang);
        Assert.DoesNotContain("rahasia", JsonSerializer.Serialize(isi));
    }

    [Fact]
    public async Task Pulihkan_MenukarTokenDanMempertahankanBatasAwal()
    {
        var (sesi, server, simpanan) = Buat();
        var batas = Sekarang.AddHours(3);
        simpanan.Isi = Tersimpan(batas);
        server.Jawab = (_, _) => ServerPalsu.Json(Login("rt-baru"));

        var hasil = await sesi.PulihkanAsync();

        Assert.NotNull(hasil);
        Assert.Equal("rt-lama", RefreshDikirim(server));
        Assert.Equal(Gudang, sesi.Ruang);
        Assert.Equal("rt-baru", simpanan.Isi!.RefreshToken);
        Assert.Equal(batas, simpanan.Isi.BerlakuSampai);
    }

    [Fact]
    public async Task Pulihkan_TokenTanpaKonteks_MemilihWewenangYangTersimpan()
    {
        var (sesi, server, simpanan) = Buat();
        simpanan.Isi = Tersimpan(Sekarang.AddHours(3));
        server.Jawab = (_, path) => ServerPalsu.Json(Login("rt-baru", aktif: path.EndsWith("switch-context")));

        var hasil = await sesi.PulihkanAsync();

        Assert.Equal("CASHIER", hasil!.Aktif!.Role);
        var ganti = Assert.Single(server.Diterima, r => r.Path == "/api/v1/auth/switch-context");
        Assert.Equal(8, JsonDocument.Parse(ganti.Body!).RootElement.GetProperty("id_user_role").GetInt64());
    }

    [Fact]
    public async Task Pulihkan_LewatDelapanBelasJam_HarusMasukLagi()
    {
        var (sesi, server, simpanan) = Buat();
        simpanan.Isi = Tersimpan(Sekarang.AddSeconds(-1));

        Assert.Null(await sesi.PulihkanAsync());
        Assert.Empty(server.Diterima);
        Assert.Null(simpanan.Isi);
    }

    [Fact]
    public async Task Pulihkan_DitolakServer_SesiDihapus()
    {
        var (sesi, server, simpanan) = Buat();
        simpanan.Isi = Tersimpan(Sekarang.AddHours(3));
        server.Jawab = (_, _) => ServerPalsu.Galat(HttpStatusCode.Unauthorized, "refresh token invalid");

        Assert.Null(await sesi.PulihkanAsync());
        Assert.Null(simpanan.Isi);
    }

    [Fact]
    public async Task Pulihkan_ServerMati_SesiDibiarkanUntukDicobaLagi()
    {
        var (sesi, server, simpanan) = Buat();
        simpanan.Isi = Tersimpan(Sekarang.AddHours(3));
        server.Jawab = (_, _) => throw new HttpRequestException("putus");

        await Assert.ThrowsAsync<ApiException>(sesi.PulihkanAsync);
        Assert.NotNull(simpanan.Isi);
    }

    [Fact]
    public async Task PerbaruiToken_MenyimpanRefreshTokenBaru()
    {
        var (sesi, server, simpanan) = Buat();
        server.Jawab = (_, path) => ServerPalsu.Json(Login(path.EndsWith("login") ? "rt-1" : "rt-2"));
        var login = await sesi.MasukAsync("kasir1", "rahasia");

        await sesi.PerbaruiTokenAsync(login.Token);

        Assert.Equal("rt-2", simpanan.Isi!.RefreshToken);
        Assert.Equal(Sekarang.AddHours(18), simpanan.Isi.BerlakuSampai);
    }

    [Fact]
    public async Task AmbilToken_SetelahDelapanBelasJam_SesiBerakhir()
    {
        var jam = Sekarang;
        var server = new ServerPalsu { Jawab = (_, _) => ServerPalsu.Json(Login("rt-1")) };
        var simpanan = new SimpananMemori();
        var sesi = new SesiKasir(new AuthApi(new ErpHttp(server)), simpanan) { Jam = () => jam };
        var berakhir = 0;
        sesi.Berakhir += () => berakhir++;
        await sesi.MasukAsync("kasir1", "rahasia");

        jam = Sekarang.AddHours(18);

        await Assert.ThrowsAsync<ApiException>(sesi.AmbilTokenAsync);
        Assert.Equal(1, berakhir);
        Assert.Null(simpanan.Isi);
        Assert.Null(sesi.User);
    }

    [Fact]
    public async Task Keluar_MenghapusSesiTersimpan()
    {
        var (sesi, server, simpanan) = Buat();
        server.Jawab = (_, _) => ServerPalsu.Json(Login("rt-1"));
        await sesi.MasukAsync("kasir1", "rahasia");

        await sesi.KeluarAsync();

        Assert.Null(simpanan.Isi);
        Assert.Contains(server.Diterima, r => r.Path == "/api/v1/auth/logout");
    }
}

public class SimpananSesiBerkasTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "grandex-test-" + Guid.NewGuid().ToString("N"));
    private string Berkas => Path.Combine(_folder, "sesi.dat");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void SimpanLaluBaca_SamaDanTerenkripsi()
    {
        var simpanan = new SimpananSesiBerkas(Berkas);
        var sesi = new SesiTersimpan("rt-rahasia", 8, new User(1, "kasir1", null),
            new Ruang(4, null, "Gudang", "Toko"), DateTimeOffset.UnixEpoch.AddDays(20000));

        simpanan.Simpan(sesi);

        Assert.Equal(sesi, simpanan.Baca());
        Assert.DoesNotContain("rt-rahasia", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Berkas)));
    }

    [Fact]
    public void BerkasRusak_DianggapTidakAda()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Berkas, "bukan sesi");

        Assert.Null(new SimpananSesiBerkas(Berkas).Baca());
        Assert.False(File.Exists(Berkas));
    }
}
