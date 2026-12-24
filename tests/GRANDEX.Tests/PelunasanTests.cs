using System.Net;
using System.Net.Http;
using System.Text.Json;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.Tests;

public class AlokasiPelunasanTests
{
    [Fact]
    public void BagiUrut_MelunasiNotaTerlamaDulu()
    {
        Assert.Equal([100_000m, 50_000m, 0m], AlokasiPelunasan.BagiUrut(150_000, [100_000, 80_000, 20_000]));
    }

    [Fact]
    public void BagiUrut_UangLebih_SisanyaTidakDibagi()
    {
        Assert.Equal([100_000m, 80_000m], AlokasiPelunasan.BagiUrut(500_000, [100_000, 80_000]));
    }

    [Fact]
    public void BagiUrut_TanpaUang_SemuaNol()
    {
        Assert.Equal([0m, 0m], AlokasiPelunasan.BagiUrut(0, [100_000, 80_000]));
    }

    [Fact]
    public void Periksa_AlokasiMelebihiSisaNota()
    {
        Assert.Equal("Alokasi PJ/1 melebihi sisa tagihannya.",
            AlokasiPelunasan.Periksa(200_000, [("PJ/1", 150_000, 100_000)]));
    }

    [Fact]
    public void Periksa_TotalAlokasiMelebihiUangDiterima()
    {
        Assert.Equal("Jumlah alokasi melebihi uang yang diterima.",
            AlokasiPelunasan.Periksa(100_000, [("PJ/1", 80_000, 80_000), ("PJ/2", 30_000, 50_000)]));
    }

    [Fact]
    public void Periksa_UangKosongDitolak()
    {
        Assert.NotNull(AlokasiPelunasan.Periksa(0, [("PJ/1", 0, 10_000)]));
    }

    [Fact]
    public void Periksa_TitipanBoleh()
    {
        Assert.Null(AlokasiPelunasan.Periksa(100_000, [("PJ/1", 60_000, 60_000), ("PJ/2", 0, 50_000)]));
    }
}

public class PenerimaanApiTests
{
    private static readonly object Draft = new
    {
        id = 9, nomor = "PP/X/2026/12/0001", tanggal = "2026-12-24T00:00:00Z", metode = "TUNAI",
        jumlah = "150000.00", jumlah_dialokasikan = "150000.00", sisa_belum_dialokasikan = "0.00", status = "DRAFT",
    };

    [Fact]
    public async Task BuatDraft_MengirimAlokasiSnakeCase()
    {
        var server = new ServerPalsu { Jawab = (_, _) => ServerPalsu.Json(Draft, HttpStatusCode.Created) };

        var hasil = await new PenerimaanApi(new ErpHttp(server)).BuatDraftAsync(new PenerimaanBaru(
            3, "2026-12-24", "TUNAI", null, "150000", null,
            [new AlokasiInput(11, "100000"), new AlokasiInput(12, "50000")]));

        Assert.Equal("PP/X/2026/12/0001", hasil.Nomor);
        var (metode, path, body) = Assert.Single(server.Diterima);
        Assert.Equal((HttpMethod.Post, "/api/v1/penerimaan-pembayaran"), (metode, path));
        var json = JsonDocument.Parse(body!).RootElement;
        Assert.Equal(3, json.GetProperty("id_pelanggan").GetInt64());
        Assert.Equal("150000", json.GetProperty("jumlah").GetString());
        var alokasi = json.GetProperty("alokasi");
        Assert.Equal(2, alokasi.GetArrayLength());
        Assert.Equal(11, alokasi[0].GetProperty("id_penjualan").GetInt64());
        Assert.Equal("100000", alokasi[0].GetProperty("jumlah").GetString());
    }

    [Fact]
    public async Task Draft_HanyaYangBelumDisahkanMilikPelanggan()
    {
        var server = new ServerPalsu { Jawab = (_, _) => ServerPalsu.Json(new[] { Draft }) };

        var hasil = await new PenerimaanApi(new ErpHttp(server)).DraftAsync(3, CancellationToken.None);

        Assert.Single(hasil);
        Assert.StartsWith("/api/v1/penerimaan-pembayaran?status=DRAFT&id_pelanggan=3", Assert.Single(server.Diterima).Path);
    }
}

public class FormatBacaTests
{
    [Theory]
    [InlineData("150000", 150000)]
    [InlineData("150.000", 150000)]
    [InlineData("Rp 1.250.000", 1250000)]
    [InlineData("1.500,5", 1500.5)]
    [InlineData("", 0)]
    public void Baca_AngkaKasir(string teks, double harapan) =>
        Assert.Equal((decimal)harapan, GRANDEX.ViewModels.Format.Baca(teks));

    [Theory]
    [InlineData("abc")]
    [InlineData("-5000")]
    public void Baca_BukanAngka(string teks) => Assert.Null(GRANDEX.ViewModels.Format.Baca(teks));
}
