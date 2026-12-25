using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;
using GRANDEX.ViewModels;

namespace GRANDEX.Tests;

internal sealed class PrinterPalsu : IPrinterStruk
{
    public List<Kuitansi> Kuitansi { get; } = [];
    public PrinterException? Galat { get; set; }

    public Task<IReadOnlyList<string>> DaftarAsync() => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<double> LebarCetakAsync(string printer) => Task.FromResult(72d);
    public Task CetakAsync(string printer, UkuranKertas kertas, Struk struk) => Task.CompletedTask;

    public Task CetakKuitansiAsync(string printer, UkuranKertas kertas, Kuitansi kuitansi)
    {
        if (Galat is not null) throw Galat;
        Kuitansi.Add(kuitansi);
        return Task.CompletedTask;
    }
}

internal sealed class InvoicePalsu : IInvoicePdf
{
    public Task<InvoiceTersimpan> SimpanAsync(Struk struk) => throw new NotSupportedException();
}

internal sealed class ParkirMemori(bool gagalTulis = false) : ISimpananParkir
{
    private readonly List<NotaParkir> _semua = [];
    public IReadOnlyList<NotaParkir> Semua => _semua;

    public bool Tambah(NotaParkir nota)
    {
        _semua.Add(nota);
        return !gagalTulis;
    }

    public void Hapus(Guid id) => _semua.RemoveAll(n => n.Id == id);
}

public class SimpananParkirBerkasTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "grandex-test-" + Guid.NewGuid().ToString("N"));
    private string Berkas => Path.Combine(_folder, "parkir.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static NotaParkir Nota(long total) => new(
        Guid.NewGuid(), 4, DateTimeOffset.UnixEpoch.AddDays(20000), "Kasir Satu", 500, total, 7,
        [new BarisParkir(1, "Kopi", 2, 3, 12_500.5m, 10)]);

    [Fact]
    public void BertahanSetelahAplikasiDibukaUlang()
    {
        var (a, b) = (Nota(1000), Nota(2000));
        var simpanan = new SimpananParkirBerkas(Berkas);

        Assert.True(simpanan.Tambah(a));
        Assert.True(simpanan.Tambah(b));
        simpanan.Hapus(a.Id);

        var isi = Assert.Single(new SimpananParkirBerkas(Berkas).Semua);
        Assert.Equal((b.Id, 2000m, 7L), (isi.Id, isi.Total, isi.IdDraft!.Value));
        Assert.Equal(b.Baris[0], isi.Baris[0]);
    }

    [Fact]
    public void BerkasRusak_MulaiKosongDanTetapBisaDipakai()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Berkas, "bukan json");
        var simpanan = new SimpananParkirBerkas(Berkas);

        Assert.Empty(simpanan.Semua);
        Assert.True(simpanan.Tambah(Nota(1000)));
    }

    [Fact]
    public void GagalMenulis_DilaporkanTapiNotanyaTetapAda()
    {
        Directory.CreateDirectory(Berkas); // Nama berkasnya sudah dipakai folder.
        var simpanan = new SimpananParkirBerkas(Berkas);

        Assert.False(simpanan.Tambah(Nota(1000)));
        Assert.Single(simpanan.Semua);
    }
}

public class TahanNotaTests : IDisposable
{
    private readonly string _pengaturan = Path.Combine(Path.GetTempPath(), $"grandex-test-{Guid.NewGuid():N}.json");
    private readonly ServerPalsu _server = new();

    private StatusKoneksi _koneksi = null!;

    /// <summary>Katalog di server; harga dan barangnya bisa diubah di tengah test.</summary>
    private object[] _katalog = [Barang(1, "Kopi", "10000", 20), Barang(2, "Gula", "5000", 20)];

    public void Dispose() => File.Delete(_pengaturan);

    private static object Barang(long id, string nama, string harga, long stok) => new
    {
        id, kode_barang = "B" + id, nama, stok_akhir = stok,
        satuan = new[] { new { id_satuan = 1, nama_satuan = "pcs", faktor = 1, id_harga_jual = 100 + id, harga } },
    };

    private async Task<KasirViewModel> BuatAsync(ISimpananParkir? simpanan = null, bool muat = true)
    {
        _server.Jawab = (_, path) => path.StartsWith("/api/v1/pos/product")
            ? ServerPalsu.Json(_katalog)
            : ServerPalsu.Galat(HttpStatusCode.BadRequest, "Stok tidak cukup");
        _koneksi = new StatusKoneksi(_server);
        var http = new ErpHttp(_server, koneksi: _koneksi);
        var sesi = new SesiKasir(new AuthApi(http), new SimpananMemori()) { Ruang = new Ruang(4, "G1", "Gudang", "Toko") };
        var pengaturan = new PengaturanKasir(_pengaturan);
        pengaturan.Simpan(new PilihanKasir(PungutPpn: false));
        var (printer, invoice, pelanggan) = (new PrinterPalsu(), new InvoicePalsu(), new PelangganApi(http));
        var kasir = new KasirViewModel(
            new ProdukApi(http), new PenjualanApi(http), pelanggan, sesi, pengaturan, printer, invoice,
            new RiwayatViewModel(new RiwayatApi(http), sesi, pengaturan, printer, invoice),
            new PengaturanViewModel(pengaturan, printer),
            new PelunasanViewModel(pelanggan, new PenerimaanApi(http), sesi, pengaturan, printer),
            new ParkirViewModel(simpanan ?? new ParkirMemori(), sesi), _koneksi);
        if (muat) await kasir.MuatCommand.ExecuteAsync(null);
        return kasir;
    }

    private static void Isi(KasirViewModel kasir, string kode, int jumlah)
    {
        kasir.Cari = kode;
        kasir.ScanCommand.Execute(null);
        kasir.BarisTerpilih!.JumlahTeks = jumlah.ToString();
    }

    private static void Lanjutkan(KasirViewModel kasir, int urutan = 0) =>
        kasir.Parkir.LanjutkanCommand.Execute(kasir.Parkir.Daftar[urutan]);

    [Fact]
    public async Task TahanLaluLanjutkan_IsiKeranjangKembaliUtuh()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B1", 3);
        kasir.TekanCommand.Execute("Harga");
        foreach (var angka in new[] { "9", "00", "0" }) kasir.TekanCommand.Execute(angka);
        kasir.TekanCommand.Execute("Diskon");
        foreach (var angka in new[] { "1", "0" }) kasir.TekanCommand.Execute(angka);
        Isi(kasir, "B2", 2);
        kasir.AturDiskonNotaCommand.Execute(null);
        foreach (var angka in new[] { "3", "00" }) kasir.TekanCommand.Execute(angka);
        // 3 × 9.000 − 10% + 2 × 5.000 − 300
        Assert.Equal(34_000, kasir.Total);

        kasir.TahanCommand.Execute(null);

        Assert.True(kasir.Kosong);
        Assert.Equal(0, kasir.Total);
        Assert.True(kasir.KeluarCommand.CanExecute(null));
        Assert.Equal("Ditahan (1)", kasir.Parkir.JumlahLabel);

        Lanjutkan(kasir);

        Assert.Equal(34_000, kasir.Total);
        Assert.Equal([("Kopi", 3), ("Gula", 2)], kasir.Baris.Select(b => (b.Nama, b.Jumlah)));
        Assert.Equal(300, kasir.DiskonNota);
        Assert.False(kasir.Parkir.AdaNota);
        Assert.False(kasir.AdaGalatBayar);
    }

    [Fact]
    public async Task RingkasanKeranjang_HanyaMenampilkanYangBerarti()
    {
        var kasir = await BuatAsync(); // PPN tidak dipungut.
        Isi(kasir, "B1", 2);
        Assert.Equal((false, false, false), (kasir.TampilPpn, kasir.TampilSubtotal, kasir.AdaDiskonNota));

        kasir.AturDiskonNotaCommand.Execute(null);
        foreach (var angka in new[] { "5", "00" }) kasir.TekanCommand.Execute(angka);

        Assert.Equal((false, true, true), (kasir.TampilPpn, kasir.TampilSubtotal, kasir.AdaDiskonNota));
    }

    [Fact]
    public async Task Lanjutkan_SaatKeranjangTerisi_KeranjangItuIkutDitahan()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B1", 1);
        kasir.TahanCommand.Execute(null);
        Isi(kasir, "B2", 4);

        Lanjutkan(kasir);

        Assert.Equal("Kopi", Assert.Single(kasir.Baris).Nama);
        Assert.Equal("Gula", Assert.Single(kasir.Parkir.Daftar).Judul);
    }

    [Fact]
    public async Task Lanjutkan_HargaBerubahDanBarangHilang_KasirDiberiTahu()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B1", 1);
        Isi(kasir, "B2", 1);
        kasir.TahanCommand.Execute(null);
        _katalog = [Barang(1, "Kopi", "12000", 20)];
        await kasir.MuatCommand.ExecuteAsync(null);

        Lanjutkan(kasir);

        Assert.Equal(12_000, kasir.Total);
        Assert.Contains("Gula", kasir.GalatBayar);
        Assert.Contains("dari Rp 15.000 menjadi Rp 12.000", kasir.GalatBayar);
    }

    [Fact]
    public async Task Lanjutkan_SemuaBarangHilang_NotaTidakIkutTerhapus()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B2", 1);
        kasir.TahanCommand.Execute(null);
        _katalog = [Barang(1, "Kopi", "10000", 20)];
        await kasir.MuatCommand.ExecuteAsync(null);

        Lanjutkan(kasir);

        Assert.True(kasir.Kosong);
        Assert.True(kasir.Parkir.AdaGalat);
        Assert.Single(kasir.Parkir.Daftar);
    }

    [Fact]
    public async Task Lanjutkan_StokBerkurang_JumlahTetapDanDicegahSaatBayar()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B1", 5);
        kasir.TahanCommand.Execute(null);
        _katalog = [Barang(1, "Kopi", "10000", 2)];
        await kasir.MuatCommand.ExecuteAsync(null);

        Lanjutkan(kasir);
        Assert.Equal(5, Assert.Single(kasir.Baris).Jumlah);
        await kasir.BayarCommand.ExecuteAsync(null);

        Assert.True(kasir.IsJual);
        Assert.Contains("Kopi (sisa 2 pcs)", kasir.GalatBayar);
    }

    [Fact]
    public async Task DraftYangDitolak_DipakaiLagiSetelahDilanjutkan()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B1", 1);
        var jawabKatalog = _server.Jawab;
        _server.Jawab = (m, path) => path.EndsWith("/posting") || path.StartsWith("/api/v1/pos/")
            ? jawabKatalog(m, path)
            : ServerPalsu.Json(new { id = 7, nomor = "PJ/1", total = "10000", status = "DRAFT" });
        await kasir.BayarCommand.ExecuteAsync(null);
        kasir.PilihQrisCommand.Execute(null);
        await kasir.SelesaiCommand.ExecuteAsync(null);
        Assert.True(kasir.AdaGalatBayar);

        kasir.TahanCommand.Execute(null); // Dari tahap bayar pun boleh.
        Lanjutkan(kasir);
        _server.Diterima.Clear();
        await kasir.BayarCommand.ExecuteAsync(null);
        await kasir.SelesaiCommand.ExecuteAsync(null);

        Assert.Contains(_server.Diterima, r => (r.Metode, r.Path) == (HttpMethod.Put, "/api/v1/penjualan/7/detail"));
        Assert.DoesNotContain(_server.Diterima, r => (r.Metode, r.Path) == (HttpMethod.Post, "/api/v1/penjualan"));
    }

    [Fact]
    public async Task Lanjutkan_KatalogBelumDimuat_Ditolak()
    {
        var simpanan = new ParkirMemori();
        simpanan.Tambah(new NotaParkir(Guid.NewGuid(), 4, DateTimeOffset.UtcNow, null, 0, 10_000, null,
            [new BarisParkir(1, "Kopi", 1, 1, null, 0)]));
        var kasir = await BuatAsync(simpanan, muat: false);
        kasir.Parkir.BukaCommand.Execute(null);

        Lanjutkan(kasir);

        Assert.True(kasir.Parkir.AdaGalat);
        Assert.Single(simpanan.Semua);
    }

    [Fact]
    public async Task NotaRuangLain_TidakDitampilkan()
    {
        var simpanan = new ParkirMemori();
        simpanan.Tambah(new NotaParkir(Guid.NewGuid(), 99, DateTimeOffset.UtcNow, null, 0, 10_000, null,
            [new BarisParkir(1, "Kopi", 1, 1, null, 0)]));
        var kasir = await BuatAsync(simpanan);

        kasir.Parkir.BukaCommand.Execute(null);

        Assert.False(kasir.Parkir.AdaNota);
    }

    [Fact]
    public async Task Buang_PerluDitekanDuaKali()
    {
        var kasir = await BuatAsync();
        Isi(kasir, "B1", 1);
        kasir.TahanCommand.Execute(null);
        var nota = kasir.Parkir.Daftar[0];

        kasir.Parkir.BuangCommand.Execute(nota);
        Assert.Equal("Yakin buang?", nota.BuangLabel);
        Assert.True(kasir.Parkir.AdaNota);

        kasir.Parkir.BuangCommand.Execute(nota);
        Assert.False(kasir.Parkir.AdaNota);
    }

    [Fact]
    public async Task GagalTersimpan_KasirDiperingatkan()
    {
        var kasir = await BuatAsync(new ParkirMemori(gagalTulis: true));
        Isi(kasir, "B1", 1);

        kasir.TahanCommand.Execute(null);

        Assert.Contains("gagal disimpan", kasir.GalatBayar);
        Assert.True(kasir.Parkir.AdaNota);
    }
}
