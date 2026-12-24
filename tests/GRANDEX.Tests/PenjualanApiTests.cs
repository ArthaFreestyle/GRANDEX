using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using GRANDEX.Api;
using GRANDEX.Models;

namespace GRANDEX.Tests;

/// <summary>Server palsu: setiap permintaan dicatat, jawabannya diatur per test.</summary>
internal sealed class ServerPalsu : HttpMessageHandler, IHttpClientFactory
{
    public List<(HttpMethod Metode, string Path, string? Body)> Diterima { get; } = [];
    public Func<HttpMethod, string, HttpResponseMessage> Jawab { get; set; } =
        (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);

    public HttpClient CreateClient(string name) =>
        new(this, disposeHandler: false) { BaseAddress = new Uri("http://server.test") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Diterima.Add((request.Method, request.RequestUri!.PathAndQuery, body));
        return Jawab(request.Method, request.RequestUri.PathAndQuery);
    }

    public static HttpResponseMessage Json(object data, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { data }), Encoding.UTF8, "application/json")
    };

    public static HttpResponseMessage Galat(HttpStatusCode status, string pesan) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { errors = pesan }), Encoding.UTF8, "application/json")
    };
}

public class PenjualanApiTests
{
    private static readonly object NotaPosted = new { id = 7, nomor = "PJ/X/2026/12/0001", total = "1000", status = "POSTED" };
    private static readonly object NotaDraft = new { id = 7, nomor = "PJ/X/2026/12/0001", total = "1000", status = "DRAFT" };

    private static PenjualanRequest Nota(string diskon = "5000") => new(
        "2026-12-24", 3, null, "TUNAI", diskon, "0", "0",
        [new PenjualanDetailInput(1, 2, "1", null, "10000", "0")]);

    [Fact]
    public async Task DraftBaru_MengirimDiskonNota()
    {
        var server = new ServerPalsu { Jawab = (_, _) => ServerPalsu.Json(NotaDraft, HttpStatusCode.Created) };

        await new PenjualanApi(new ErpHttp(server)).SimpanDraftAsync(null, Nota());

        var (metode, path, body) = Assert.Single(server.Diterima);
        Assert.Equal(HttpMethod.Post, metode);
        Assert.Equal("/api/v1/penjualan", path);
        Assert.Equal("5000", JsonDocument.Parse(body!).RootElement.GetProperty("diskon_nota").GetString());
    }

    [Fact]
    public async Task DraftLama_BarisDuluLaluHeaderDenganDiskon()
    {
        var server = new ServerPalsu { Jawab = (_, _) => ServerPalsu.Json(NotaDraft) };

        await new PenjualanApi(new ErpHttp(server)).SimpanDraftAsync(7, Nota("2500"));

        Assert.Collection(server.Diterima,
            r => Assert.Equal((HttpMethod.Put, "/api/v1/penjualan/7/detail"), (r.Metode, r.Path)),
            r =>
            {
                Assert.Equal((HttpMethod.Patch, "/api/v1/penjualan/7"), (r.Metode, r.Path));
                Assert.Equal("2500", JsonDocument.Parse(r.Body!).RootElement.GetProperty("diskon_nota").GetString());
            });
    }

    [Fact]
    public async Task Posting_Berhasil()
    {
        var server = new ServerPalsu { Jawab = (_, _) => ServerPalsu.Json(NotaPosted) };

        var nota = await new PenjualanApi(new ErpHttp(server)).PostingAsync(7);

        Assert.Equal(Penjualan.Posted, nota.Status);
        Assert.Single(server.Diterima);
    }

    [Fact]
    public async Task Posting409_TapiSudahPosted_DianggapBerhasil()
    {
        // Jawaban posting pertama hilang; kasir menekan "Coba lagi" dan server menjawab sudah diposting.
        var server = new ServerPalsu
        {
            Jawab = (m, _) => m == HttpMethod.Post
                ? ServerPalsu.Galat(HttpStatusCode.Conflict, "Nota sudah diposting")
                : ServerPalsu.Json(NotaPosted)
        };

        var nota = await new PenjualanApi(new ErpHttp(server)).PostingAsync(7);

        Assert.Equal(Penjualan.Posted, nota.Status);
        Assert.Equal(HttpMethod.Get, server.Diterima[^1].Metode);
    }

    [Fact]
    public async Task Posting409_MasihDraft_GalatAsliDiteruskan()
    {
        var server = new ServerPalsu
        {
            Jawab = (m, _) => m == HttpMethod.Post
                ? ServerPalsu.Galat(HttpStatusCode.Conflict, "Periode sudah ditutup")
                : ServerPalsu.Json(NotaDraft)
        };

        var e = await Assert.ThrowsAsync<ApiException>(() => new PenjualanApi(new ErpHttp(server)).PostingAsync(7));

        Assert.IsNotType<StatusBelumPastiException>(e);
        Assert.Equal("Periode sudah ditutup", e.Message);
    }

    [Fact]
    public async Task KoneksiPutus_StatusBelumPasti()
    {
        var server = new ServerPalsu { Jawab = (_, _) => throw new HttpRequestException("putus") };

        await Assert.ThrowsAsync<StatusBelumPastiException>(() => new PenjualanApi(new ErpHttp(server)).PostingAsync(7));
    }

    [Fact]
    public async Task TanpaJawaban_DanMasihDraft_StatusBelumPasti()
    {
        // Posting mungkin masih diproses server, jadi DRAFT belum berarti gagal.
        var server = new ServerPalsu
        {
            Jawab = (m, _) => m == HttpMethod.Post ? throw new HttpRequestException("putus") : ServerPalsu.Json(NotaDraft)
        };

        await Assert.ThrowsAsync<StatusBelumPastiException>(() => new PenjualanApi(new ErpHttp(server)).PostingAsync(7));
    }
}

public class PelangganApiTests
{
    [Fact]
    public async Task Piutang_MenjumlahkanSisaDiSemuaHalaman()
    {
        var server = new ServerPalsu
        {
            Jawab = (_, path) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    data = path.Contains("page=1")
                        ? new[] { new { id_penjualan = 1, nomor = "A", total = "100000", sisa_piutang = "40000.50" } }
                        : new[] { new { id_penjualan = 2, nomor = "B", total = "25000", sisa_piutang = "25000" } },
                    paging = new { page = 1, size = 100, total_item = 2, total_page = 2 }
                }), Encoding.UTF8, "application/json")
            }
        };

        var piutang = await new PelangganApi(new ErpHttp(server)).PiutangAsync(9, CancellationToken.None);

        Assert.Equal(65_000.50m, piutang);
        Assert.All(server.Diterima, r => Assert.StartsWith("/api/v1/pelanggan/9/piutang?", r.Path));
    }
}
