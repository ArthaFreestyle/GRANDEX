using System.IO;
using System.Net;
using System.Net.Http;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;
using GRANDEX.ViewModels;

namespace GRANDEX.Tests;

public class StatusKoneksiTests
{
    private readonly ServerPalsu _server = new();
    private readonly StatusKoneksi _koneksi;
    private DateTimeOffset _jam = DateTimeOffset.UtcNow;

    public StatusKoneksiTests() => _koneksi = new StatusKoneksi(_server) { Jam = () => _jam };

    private Task<ApiException> GagalAsync(CancellationToken ct = default) => Assert.ThrowsAsync<ApiException>(
        () => new ErpHttp(_server, koneksi: _koneksi).KirimAsync<object>(HttpMethod.Get, "/x", ct: ct));

    [Fact]
    public async Task PermintaanTanpaJawaban_Putus_LaluPulihLewatHealth()
    {
        var berubah = 0;
        _koneksi.Berubah += () => berubah++;
        _server.Jawab = (_, _) => throw new HttpRequestException("putus");
        await GagalAsync();
        Assert.True(_koneksi.Putus);

        await _koneksi.PeriksaAsync();
        Assert.True(_koneksi.Putus);

        _server.Jawab = (_, _) => new HttpResponseMessage(HttpStatusCode.OK);
        await _koneksi.PeriksaAsync();

        Assert.False(_koneksi.Putus);
        Assert.Equal("/health", _server.Diterima[^1].Path);
        Assert.Equal(2, berubah);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, true)]
    public async Task JawabanGalat_TetapTerhubung_KecualiBackendMatiDiBelakangProxy(HttpStatusCode status, bool putus)
    {
        _server.Jawab = (_, _) => ServerPalsu.Galat(status, "galat");

        await GagalAsync();

        Assert.Equal(putus, _koneksi.Putus);
    }

    [Fact]
    public async Task BaruSajaDijawab_HealthTidakDitanya()
    {
        _server.Jawab = (_, _) => new HttpResponseMessage(HttpStatusCode.OK);
        await _koneksi.PeriksaAsync();
        _jam += TimeSpan.FromSeconds(10);
        await _koneksi.PeriksaAsync();
        Assert.Single(_server.Diterima);

        _jam += TimeSpan.FromSeconds(10);
        await _koneksi.PeriksaAsync();
        Assert.Equal(2, _server.Diterima.Count);
    }

    [Fact]
    public void PermintaanLamaYangGagal_TidakMenimpaJawabanYangLebihBaru()
    {
        var mulai = _jam;
        _jam += TimeSpan.FromSeconds(20);
        _koneksi.Dijawab(HttpStatusCode.OK);

        _koneksi.TidakDijawab(mulai);

        Assert.False(_koneksi.Putus);
    }

    [Fact]
    public async Task DibatalkanAplikasi_BukanPutus()
    {
        using var batal = new CancellationTokenSource();
        _server.Jawab = (_, _) =>
        {
            batal.Cancel();
            throw new OperationCanceledException(batal.Token);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ErpHttp(_server, koneksi: _koneksi)
            .KirimAsync<object>(HttpMethod.Get, "/x", ct: batal.Token));

        Assert.False(_koneksi.Putus);
    }
}

public class KoneksiKasirTests : IDisposable
{
    private readonly string _pengaturan = Path.Combine(Path.GetTempPath(), $"grandex-test-{Guid.NewGuid():N}.json");
    private readonly ServerPalsu _server = new();
    private bool _mati;
    private long _stok = 5;

    public void Dispose() => File.Delete(_pengaturan);

    private int JumlahKatalog => _server.Diterima.Count(r => r.Path.StartsWith("/api/v1/pos/product"));

    private async Task<KasirViewModel> BuatAsync()
    {
        _server.Jawab = (_, path) => _mati ? throw new HttpRequestException("putus") : path switch
        {
            "/health" => new HttpResponseMessage(HttpStatusCode.OK),
            "/api/v1/auth/login" => ServerPalsu.Json(new
            {
                token = "t", expires_at = DateTimeOffset.UtcNow.AddHours(1), refresh_token = "r",
                user = new { id = 1, username = "kasir1", nama_lengkap = "Kasir Satu" }, grants = Array.Empty<object>(),
            }),
            _ => ServerPalsu.Json(new[]
            {
                new
                {
                    id = 1, kode_barang = "B1", nama = "Kopi", stok_akhir = _stok,
                    satuan = new[] { new { id_satuan = 1, nama_satuan = "pcs", faktor = 1, id_harga_jual = 9, harga = "10000" } },
                }
            }),
        };
        var koneksi = new StatusKoneksi(_server);
        var http = new ErpHttp(_server, koneksi: koneksi);
        var sesi = new SesiKasir(new AuthApi(http), new SimpananMemori());
        await sesi.MasukAsync("kasir1", "x");
        sesi.Ruang = new Ruang(4, "G1", "Gudang", "Toko");
        var pengaturan = new PengaturanKasir(_pengaturan);
        var (printer, invoice, pelanggan) = (new PrinterPalsu(), new InvoicePalsu(), new PelangganApi(http));
        return new KasirViewModel(
            new ProdukApi(http), new PenjualanApi(http), pelanggan, sesi, pengaturan, printer, invoice,
            new RiwayatViewModel(new RiwayatApi(http), sesi, pengaturan, printer, invoice),
            new PengaturanViewModel(pengaturan, printer),
            new PelunasanViewModel(pelanggan, new PenerimaanApi(http), sesi, pengaturan, printer),
            new ParkirViewModel(new ParkirMemori(), sesi), koneksi);
    }

    [Fact]
    public async Task Putus_TandaMuncul_LaluHilangDanStokDiambilUlang()
    {
        var kasir = await BuatAsync();
        await kasir.MuatCommand.ExecuteAsync(null);
        Assert.False(kasir.KoneksiPutus);
        var berubah = new List<string?>();
        kasir.PropertyChanged += (_, e) => berubah.Add(e.PropertyName);

        _mati = true;
        await kasir.MuatCommand.ExecuteAsync(null);
        Assert.True(kasir.KoneksiPutus);
        Assert.Contains(nameof(kasir.KoneksiPutus), berubah);
        Assert.StartsWith("Stok terakhir diperbarui pukul ", kasir.KeteranganKoneksi);

        (_mati, _stok) = (false, 0);
        var sebelum = JumlahKatalog;
        await kasir.PeriksaKoneksiAsync();

        Assert.False(kasir.KoneksiPutus);
        Assert.Equal(sebelum + 1, JumlahKatalog);
        Assert.False(kasir.ProdukTampil[0].Tersedia);

        // Sudah segar: pemeriksaan berikutnya tidak mengambil katalog lagi.
        await kasir.PeriksaKoneksiAsync();
        Assert.Equal(sebelum + 1, JumlahKatalog);
    }

    [Fact]
    public async Task GagalSejakAwal_DaftarTerisiSendiriSaatTersambung()
    {
        var kasir = await BuatAsync();
        _mati = true;
        await kasir.MuatCommand.ExecuteAsync(null);
        Assert.True(kasir.AdaGalatDaftar);

        _mati = false;
        await kasir.PeriksaKoneksiAsync();

        Assert.False(kasir.AdaGalatDaftar);
        Assert.Single(kasir.ProdukTampil);
    }

    [Fact]
    public async Task KeranjangTerisi_TidakDisentuhSaatTersambungLagi()
    {
        var kasir = await BuatAsync();
        await kasir.MuatCommand.ExecuteAsync(null);
        kasir.Cari = "B1";
        kasir.ScanCommand.Execute(null);
        _mati = true;
        await kasir.MuatCommand.ExecuteAsync(null);

        _mati = false;
        var sebelum = JumlahKatalog;
        await kasir.PeriksaKoneksiAsync();

        Assert.False(kasir.KoneksiPutus);
        Assert.Equal(sebelum, JumlahKatalog);
        Assert.Single(kasir.Baris);
    }
}
