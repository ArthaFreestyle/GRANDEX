using System.IO;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;
using GRANDEX.ViewModels;

namespace GRANDEX.Tests;

public class FilterRiwayatTests
{
    private readonly ServerPalsu _server = new() { Jawab = (_, _) => ServerPalsu.Json(Array.Empty<object>()) };

    private RiwayatViewModel Buat()
    {
        var http = new ErpHttp(_server);
        var sesi = new SesiKasir(new AuthApi(http), new SimpananMemori()) { Ruang = new Ruang(4, "G1", "Gudang", "Toko") };
        var pengaturan = new PengaturanKasir(Path.Combine(Path.GetTempPath(), $"grandex-test-{Guid.NewGuid():N}.json"));
        return new RiwayatViewModel(new RiwayatApi(http), sesi, pengaturan, new PrinterPalsu(), new InvoicePalsu());
    }

    private string Terakhir => _server.Diterima[^1].Path;

    [Fact]
    public async Task Awal_TidakMenyaringPembayaran()
    {
        await Buat().BukaCommand.ExecuteAsync(null);

        Assert.DoesNotContain("_pembayaran=", Terakhir);
    }

    [Fact]
    public async Task BonBelumDibayar_MengirimJenisDanStatus()
    {
        var riwayat = Buat();
        await riwayat.BukaCommand.ExecuteAsync(null);
        Assert.False(riwayat.TampilStatusBayar);

        await riwayat.PilihPembayaranCommand.ExecuteAsync(riwayat.Pembayaran.Single(p => p.Nilai == "KREDIT"));
        Assert.True(riwayat.TampilStatusBayar);
        Assert.Contains("&jenis_pembayaran=KREDIT", Terakhir);
        Assert.DoesNotContain("status_pembayaran", Terakhir);

        await riwayat.PilihStatusBayarCommand.ExecuteAsync(riwayat.StatusBayar.Single(p => p.Nilai == "BELUM"));
        Assert.Contains("&jenis_pembayaran=KREDIT&status_pembayaran=BELUM", Terakhir);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StatusBayarDisembunyikan_TidakLagiMenyaring(bool lewatStatusNota)
    {
        var riwayat = Buat();
        await riwayat.BukaCommand.ExecuteAsync(null);
        await riwayat.PilihPembayaranCommand.ExecuteAsync(riwayat.Pembayaran.Single(p => p.Nilai == "KREDIT"));
        await riwayat.PilihStatusBayarCommand.ExecuteAsync(riwayat.StatusBayar.Single(p => p.Nilai == "BELUM"));

        if (lewatStatusNota)
            await riwayat.PilihStatusCommand.ExecuteAsync(riwayat.Status.Single(s => s.Nilai == "BATAL"));
        else
            await riwayat.PilihPembayaranCommand.ExecuteAsync(riwayat.Pembayaran.Single(p => p.Nilai == "TUNAI"));

        Assert.False(riwayat.TampilStatusBayar);
        Assert.DoesNotContain("status_pembayaran", Terakhir);
    }
}
