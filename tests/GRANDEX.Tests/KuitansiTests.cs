using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Documents;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;
using GRANDEX.ViewModels;

namespace GRANDEX.Tests;

public class KuitansiTests : IDisposable
{
    private readonly string _pengaturan = Path.Combine(Path.GetTempPath(), $"grandex-test-{Guid.NewGuid():N}.json");
    private static readonly Ruang Ruang = new(4, "G1", "Gudang Depan", "Toko Contoh");

    public void Dispose() => File.Delete(_pengaturan);

    private static Penerimaan Terima(string status = "DRAFT", string titipan = "0.00", string? referensi = null) => new(
        9, "PP/TC/2026/12/0001", DateTimeOffset.Parse("2026-12-24T00:00:00Z"), "TUNAI", "150000.00", "150000.00",
        titipan, status, "Budi", referensi, [new AlokasiPenerimaan("PJ/TC/2026/12/0042", "150000.00")],
        DateTimeOffset.Parse("2026-12-24T03:30:00Z"), 1);

    [Fact]
    public void Draft_MenyebutMenungguPengesahan()
    {
        var k = PelunasanViewModel.SusunKuitansi(Terima(), Ruang, new User(1, "kasir1", "Kasir Satu"));

        Assert.Contains("Menunggu pengesahan", k.Catatan);
        Assert.Equal(("Toko Contoh", "Budi", "Kasir Satu", "Rp 150.000"), (k.Toko, k.Pelanggan, k.Kasir, k.Jumlah));
        Assert.Equal([("PJ/TC/2026/12/0042", "Rp 150.000")], k.Alokasi);
        Assert.Contains("10.30", k.Waktu); // Jam dibuatnya dalam WIB, bukan tengah malam dari tanggal dokumen.
        Assert.Null(k.Titipan);
        Assert.Null(PelunasanViewModel.SusunKuitansi(Terima("POSTED"), Ruang, null).Catatan);
    }

    [Fact]
    public void DibuatKasirLain_NamaKasirTidakDitebak() =>
        Assert.Null(PelunasanViewModel.SusunKuitansi(Terima(), Ruang, new User(2, "kasir2", "Kasir Dua")).Kasir);

    [Theory]
    [InlineData(UkuranKertas.Mm58)]
    [InlineData(UkuranKertas.Mm80)]
    public void Dokumen_MemuatSemuaIsi(UkuranKertas kertas)
    {
        var teks = "";
        var thread = new Thread(() =>
        {
            var k = PelunasanViewModel.SusunKuitansi(Terima(titipan: "25000.00", referensi: "TRX-1"), Ruang, null);
            var dokumen = DokumenStruk.BuatKuitansi(k, kertas, new Size(302, 1000), new Rect(0, 0, 302, 1000));
            teks = new TextRange(dokumen.ContentStart, dokumen.ContentEnd).Text;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        foreach (var isi in new[] { "KUITANSI PELUNASAN BON", "PP/TC/2026/12/0001", "Budi", "TRX-1", "PJ/TC/2026/12/0042",
                     "Titipan", "Rp 25.000", "Rp 150.000", "Menunggu pengesahan" })
            Assert.Contains(isi, teks);
    }

    private (PelunasanViewModel Vm, ServerPalsu Server, PrinterPalsu Printer) Buat(string status, string? printer = "Kasir58")
    {
        var server = new ServerPalsu
        {
            Jawab = (_, _) => ServerPalsu.Json(new
            {
                id = 9, nomor = "PP/1", tanggal = "2026-12-24T00:00:00Z", metode = "TUNAI", jumlah = "50000.00",
                jumlah_dialokasikan = "50000.00", sisa_belum_dialokasikan = "0.00", status, nama_pelanggan = "Budi",
                alokasi = new[] { new { nomor_penjualan = "PJ/1", jumlah = "50000.00" } }, created_by = 1,
            })
        };
        var http = new ErpHttp(server);
        var sesi = new SesiKasir(new AuthApi(http), new SimpananMemori()) { Ruang = Ruang };
        var pengaturan = new PengaturanKasir(_pengaturan);
        pengaturan.Simpan(new PilihanKasir(Printer: printer));
        var palsu = new PrinterPalsu();
        return (new PelunasanViewModel(new PelangganApi(http), new PenerimaanApi(http), sesi, pengaturan, palsu), server, palsu);
    }

    [Fact]
    public async Task CetakDariDaftarDraft_MengambilAlokasinyaDulu()
    {
        var (vm, server, printer) = Buat("DRAFT");

        await vm.CetakKuitansiCommand.ExecuteAsync(new DraftPelunasan(Terima()));

        Assert.Equal((HttpMethod.Get, "/api/v1/penerimaan-pembayaran/9"), (server.Diterima[0].Metode, server.Diterima[0].Path));
        Assert.Equal([("PJ/1", "Rp 50.000")], Assert.Single(printer.Kuitansi).Alokasi);
        Assert.False(vm.StatusKuitansiGalat);
    }

    [Fact]
    public async Task SudahDibatalkan_TidakDicetak()
    {
        var (vm, _, printer) = Buat("BATAL");

        await vm.CetakKuitansiCommand.ExecuteAsync(new DraftPelunasan(Terima()));

        Assert.Empty(printer.Kuitansi);
        Assert.True(vm.StatusKuitansiGalat);
    }

    [Fact]
    public async Task TanpaPrinterAtauPrinterGagal_KasirDiberiTahu()
    {
        var (tanpa, server, _) = Buat("DRAFT", printer: null);
        await tanpa.CetakKuitansiCommand.ExecuteAsync(new DraftPelunasan(Terima()));
        Assert.True(tanpa.StatusKuitansiGalat);
        Assert.Empty(server.Diterima);

        var (gagal, _, printer) = Buat("DRAFT");
        printer.Galat = new PrinterException("Kertas habis.");
        await gagal.CetakKuitansiCommand.ExecuteAsync(new DraftPelunasan(Terima()));
        Assert.Contains("Kertas habis.", gagal.StatusKuitansi);
    }
}
