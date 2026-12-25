using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using GRANDEX.Api;
using GRANDEX.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GRANDEX.Tests;

public class LogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "grandex-test-" + Guid.NewGuid().ToString("N"));
    private readonly ServerPalsu _server = new();
    private readonly LogBerkas _berkas;
    private DateTimeOffset _jam = new(2026, 12, 25, 3, 0, 0, TimeSpan.Zero);

    public LogTests() => _berkas = new LogBerkas(_folder) { Jam = () => _jam };

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string Isi(string hari = "2026-12-25") =>
        Path.Combine(_folder, $"grandex-{hari}.log") is var berkas && File.Exists(berkas) ? File.ReadAllText(berkas) : "";

    private ILogger<T> Log<T>() => LoggerFactory.Create(b => b.PakaiLogBerkas(_berkas)).CreateLogger<T>();

    private ErpHttp Http() => new(_server, Log<ErpHttp>());

    // ---------- Berkas ----------

    [Fact]
    public void Baris_MemuatJamWibTingkatDanGalat()
    {
        Log<LogTests>().LogError(new InvalidOperationException("rusak"), "Gagal\nsekali");

        var isi = Isi();
        Assert.StartsWith("2026-12-25 10:00:00.000 [GALAT] LogTests: Gagal sekali", isi);
        Assert.Contains("InvalidOperationException: rusak", isi);
    }

    [Fact]
    public void HariBerganti_MenurutWib()
    {
        _jam = new DateTimeOffset(2026, 12, 25, 17, 30, 0, TimeSpan.Zero);

        Log<LogTests>().LogInformation("lewat tengah malam");

        Assert.Contains("lewat tengah malam", Isi("2026-12-26"));
    }

    [Fact]
    public void BerkasLama_Dibuang_YangLainDibiarkan()
    {
        Directory.CreateDirectory(_folder);
        string[] nama = ["grandex-2026-11-24.log", "grandex-2026-11-24.1.log", "grandex-2026-11-25.log", "catatan.log"];
        foreach (var n in nama) File.WriteAllText(Path.Combine(_folder, n), "x");

        Log<LogTests>().LogInformation("baru");

        Assert.Equal(["catatan.log", "grandex-2026-11-25.log", "grandex-2026-12-25.log"],
            Directory.GetFiles(_folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void TerlaluBesar_DipindahLaluMulaiLagi()
    {
        _berkas.UkuranMaks = 10;
        var log = Log<LogTests>();

        log.LogInformation("pertama");
        log.LogInformation("kedua");

        Assert.DoesNotContain("pertama", Isi());
        Assert.Contains("kedua", Isi());
        Assert.Contains("pertama", Isi("2026-12-25.1"));
    }

    [Fact]
    public void TidakBisaDitulis_TidakMelempar()
    {
        File.WriteAllText(_folder, "bukan folder");
        try
        {
            Log<LogTests>().LogError("hilang");
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    // ---------- Galat API ----------

    [Fact]
    public async Task GalatApi_MencatatStatus_TanpaKataYangDicari()
    {
        _server.Jawab = (_, _) => ServerPalsu.Galat(HttpStatusCode.Forbidden, "Tidak berwenang");

        await Assert.ThrowsAsync<ApiException>(() => new PelangganApi(Http()).CariAsync("Budi", CancellationToken.None));

        Assert.Contains("[AWAS] ErpHttp: GET /api/v1/pelanggan?is_aktif=true&size=20&search=*** dijawab 403", Isi());
        Assert.Contains("Tidak berwenang", Isi());
        Assert.DoesNotContain("Budi", Isi());
    }

    [Fact]
    public async Task LoginGagal_PasswordTidakTercatat()
    {
        _server.Jawab = (_, _) => throw new HttpRequestException("putus");

        await Assert.ThrowsAsync<ApiException>(() => new AuthApi(Http()).LoginAsync("kasir1", "rahasia"));

        Assert.Contains("[GALAT] ErpHttp: POST /api/v1/auth/login tidak mendapat jawaban", Isi());
        Assert.DoesNotContain("rahasia", Isi());
    }

    [Fact]
    public async Task HttpClientBawaan_TidakMencatatUrl()
    {
        // Lewat pendaftaran yang sama dengan aplikasi, karena pencatat URL dipasang oleh AddHttpClient.
        _server.Jawab = (_, _) => ServerPalsu.Json(Array.Empty<object>());
        var layanan = new ServiceCollection();
        layanan.AddLogging(b => b.PakaiLogBerkas(_berkas));
        layanan.AddSingleton<ISimpananSesi>(new SimpananMemori());
        layanan.AddGrandErp("http://server.test");
        layanan.AddHttpClient(ErpHttp.Auth).ConfigurePrimaryHttpMessageHandler(() => _server);
        await using var penyedia = layanan.BuildServiceProvider();

        await penyedia.GetRequiredService<ErpHttp>()
            .KirimAsync<List<object>>(HttpMethod.Get, "/x?search=Budi", klien: ErpHttp.Auth);
        Assert.Single(_server.Diterima);
        Assert.Equal("", Isi());

        // Pencatatnya memang tersambung: galat dari ErpHttp yang sama tetap masuk berkas.
        _server.Jawab = (_, _) => ServerPalsu.Galat(HttpStatusCode.BadRequest, "salah");
        await Assert.ThrowsAsync<ApiException>(() => penyedia.GetRequiredService<ErpHttp>()
            .KirimAsync<List<object>>(HttpMethod.Get, "/x?search=Budi", klien: ErpHttp.Auth));
        Assert.Contains("dijawab 400", Isi());
        Assert.DoesNotContain("Budi", Isi());
    }

    // ---------- Posting ----------

    [Fact]
    public async Task PostingBelumPasti_MencatatIdNota()
    {
        _server.Jawab = (_, _) => throw new HttpRequestException("putus");

        await Assert.ThrowsAsync<StatusBelumPastiException>(
            () => new PenjualanApi(Http(), Log<PenjualanApi>()).PostingAsync(7));

        Assert.Contains("[GALAT] PenjualanApi: Status nota id 7 BELUM PASTI", Isi());
    }

    [Fact]
    public async Task PostingBerhasil_MencatatNomor()
    {
        _server.Jawab = (_, _) => ServerPalsu.Json(new { id = 7, nomor = "PJ/1", total = "1000", status = "POSTED" });

        await new PenjualanApi(Http(), Log<PenjualanApi>()).PostingAsync(7);

        Assert.Contains("[INFO] PenjualanApi: Nota PJ/1 (id 7) diposting, total 1000", Isi());
    }

    // ---------- Katalog ----------

    private static HttpResponseMessage Katalog(long totalItem, long totalPage, params (long Id, long Stok)[] barang) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                data = barang.Select(b => new
                {
                    id = b.Id, kode_barang = "B" + b.Id, nama = "Barang", stok_akhir = b.Stok, satuan = Array.Empty<object>()
                }),
                paging = new { page = 1, size = 100, total_item = totalItem, total_page = totalPage }
            }), Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task Katalog_BarangHilang_Dicatat_YangSamaTidakDiulang()
    {
        var api = new ProdukApi(Http(), Log<ProdukApi>());
        _server.Jawab = (_, _) => Katalog(3, 1, (1, 5), (2, 0), (3, 4));
        await api.AmbilProdukAsync(4);
        await api.AmbilProdukAsync(4);
        Assert.Equal(1, Isi().Split("3 barang, 2 ada stoknya").Length - 1);

        // Total dari server ikut salah, jadi hanya perbandingan dengan sebelumnya yang bisa menangkapnya.
        _server.Jawab = (_, _) => Katalog(1, 1, (1, 5));
        await api.AmbilProdukAsync(4);

        Assert.Contains("[AWAS] ProdukApi: Katalog ruang 4: 2 barang hilang dibanding sebelumnya, id 2, 3", Isi());
    }

    [Fact]
    public async Task Katalog_BarisGanda_Dicatat()
    {
        _server.Jawab = (_, path) => path.EndsWith("page=1") ? Katalog(3, 2, (1, 5), (2, 5)) : Katalog(3, 2, (2, 5));

        await new ProdukApi(Http(), Log<ProdukApi>()).AmbilProdukAsync(4);

        Assert.Contains("1 baris ganda, tersisa 2 barang", Isi());
    }

    [Fact]
    public async Task HalamanTidakCocok_MencatatRincianTiapHalaman()
    {
        _server.Jawab = (_, path) => path.EndsWith("page=1") ? Katalog(5, 3, (1, 5), (2, 5)) : Katalog(3, 2, (3, 5));

        await Assert.ThrowsAsync<ApiException>(() => new ProdukApi(Http()).AmbilProdukAsync(4));

        Assert.Contains("terbaca 3 dari 5: hal 1 = 2 baris, total_item 5, total_page 3; hal 2 = 1 baris, total_item 3", Isi());
    }
}
