using System.Text;
using System.Text.RegularExpressions;
using GRANDEX.Models;
using GRANDEX.Services;
using GRANDEX.ViewModels;

namespace GRANDEX.Tests;

public class InvoicePdfTests
{
    private static Struk Contoh(int jumlahBarang = 3, string namaBarang = "Kopi Susu (gelas)") => new(
        "Toko Contoh", "Gudang Depan", "PJ/TC/2026/12/0042", "24 Des 2026 · 14.05", "Ani", "Budi",
        [.. Enumerable.Range(1, jumlahBarang).Select(i => new BarisStruk($"{namaBarang} {i}", "2 pcs", "15.000", "30.000"))],
        [("Subtotal", "Rp 90.000"), ("Diskon nota", "−Rp 5.000"), ("PPN 11%", "Rp 9.350")],
        "Rp 94.350", [("BON", "Rp 94.350"), ("Status", "Belum dibayar")], 94_350, StatusBayar.Belum);

    private static readonly IdentitasUsaha Identitas = new("Jl. Contoh No. 1, Bandung", "022-123456", "01.234.567.8-901.000");

    private static byte[] Buat(Struk struk) => InvoicePdf.Buat(struk, Identitas, "Ani", DateTimeOffset.UnixEpoch);

    private static string Teks(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    [Fact]
    public void BerkasPdfUtuh()
    {
        var pdf = Teks(Buat(Contoh()));

        Assert.StartsWith("%PDF-1.4", pdf);
        Assert.EndsWith("%%EOF\n", pdf);
        Assert.Contains("/Count 1", pdf);
    }

    [Fact]
    public void TabelXref_MenunjukAwalSetiapObjek()
    {
        var pdf = Teks(Buat(Contoh()));

        var xref = int.Parse(Regex.Match(pdf, @"startxref\n(\d+)").Groups[1].Value);
        Assert.Equal("xref", pdf.Substring(xref, 4));
        var posisi = Regex.Matches(pdf[xref..], @"(\d{10}) 00000 n").Select(m => int.Parse(m.Groups[1].Value)).ToList();
        Assert.NotEmpty(posisi);
        for (var i = 0; i < posisi.Count; i++) Assert.StartsWith($"{i + 1} 0 obj", pdf[posisi[i]..]);
    }

    [Fact]
    public void PanjangStream_SesuaiIsinya()
    {
        var pdf = Teks(Buat(Contoh()));

        foreach (Match m in Regex.Matches(pdf, @"/Length (\d+) >>\nstream\n"))
        {
            var mulai = m.Index + m.Length;
            Assert.Equal("\nendstream", pdf.Substring(mulai + int.Parse(m.Groups[1].Value), 10));
        }
    }

    [Fact]
    public void IsiNotaTercetak_KurungDiEscape()
    {
        var pdf = Teks(Buat(Contoh()));

        Assert.Contains("(INVOICE) Tj", pdf);
        Assert.Contains("(PJ/TC/2026/12/0042) Tj", pdf);
        Assert.Contains(@"(Kopi Susu \(gelas\) 1) Tj", pdf);
        Assert.Contains("(Budi) Tj", pdf);
        Assert.Contains("(Rp 94.350) Tj", pdf);
        // Tanda minus diganti tanda hubung; titik tengah ada di WinAnsi (0xB7, oktal 267).
        Assert.Contains("(-Rp 5.000) Tj", pdf);
        Assert.Contains(@"\267", pdf);
    }

    [Fact]
    public void BanyakBarang_BerlanjutKeHalamanBerikutnya()
    {
        var pdf = Teks(Buat(Contoh(jumlahBarang: 120)));

        var halaman = int.Parse(Regex.Match(pdf, @"/Count (\d+)").Groups[1].Value);
        Assert.True(halaman >= 3, $"hanya {halaman} halaman");
        Assert.Contains($"(Halaman {halaman} dari {halaman}) Tj", pdf);
        // Kepala tabel diulang di setiap halaman yang memuat barang; halaman terakhir boleh hanya ringkasan.
        Assert.InRange(Regex.Matches(pdf, @"\(SUBTOTAL \\\(RP\\\)\) Tj").Count, halaman - 1, halaman);
        Assert.Contains("(Kopi Susu \\(gelas\\) 120) Tj", pdf);
    }

    [Fact]
    public void KopMemuatLogoDanIdentitasPenjual()
    {
        var pdf = Teks(Buat(Contoh()));

        Assert.Contains("/Subtype /Image", pdf);
        Assert.Contains("/Logo Do", pdf);
        Assert.Contains("(Jl. Contoh No. 1, Bandung) Tj", pdf);
        Assert.Contains("NPWP 01.234.567.8-901.000", pdf);
    }

    [Fact]
    public void IdentitasKosong_TidakMeninggalkanLabel()
    {
        var pdf = Teks(InvoicePdf.Buat(Contoh(), new IdentitasUsaha(null, " ", null), null, DateTimeOffset.UnixEpoch));

        Assert.DoesNotContain("NPWP", pdf);
        Assert.DoesNotContain("Telp.", pdf);
        Assert.DoesNotContain("dicetak oleh", pdf);
    }

    [Fact]
    public void BuktiPertanggungjawaban_LengkapDiHalamanTerakhir()
    {
        var pdf = Teks(Buat(Contoh()));

        Assert.Contains("(BELUM LUNAS) Tj", pdf);
        Assert.Contains("(Sembilan puluh empat ribu tiga ratus lima puluh rupiah) Tj", pdf);
        Assert.Contains("(Hormat kami,) Tj", pdf);
        Assert.Contains("(Diterima oleh,) Tj", pdf);
        Assert.Contains("(Kasir · cap toko) Tj".Replace("·", "\\267"), pdf);
        Assert.Contains("(Cek keaslian invoice) Tj", pdf);
        Assert.Contains("dicetak oleh Ani", pdf);
        // Kode QR: ratusan kotak modul dalam satu operasi isi.
        Assert.True(Regex.Matches(pdf, @" re ").Count > 100);
    }

    [Theory]
    [InlineData(StatusBayar.Lunas, "(LUNAS) Tj")]
    [InlineData(StatusBayar.Sebagian, "(DIBAYAR SEBAGIAN) Tj")]
    public void CapMengikutiStatus(StatusBayar status, string cap)
    {
        Assert.Contains(cap, Teks(Buat(Contoh() with { Status = status })));
    }

    [Fact]
    public void Salinan_BertandaAirDiSetiapHalaman()
    {
        var asli = Teks(Buat(Contoh(jumlahBarang: 120)));
        var salinan = Teks(Buat(Contoh(jumlahBarang: 120) with { Salinan = true }));

        Assert.DoesNotContain("(SALINAN) Tj", asli);
        var halaman = int.Parse(Regex.Match(salinan, @"/Count (\d+)").Groups[1].Value);
        Assert.Equal(halaman, Regex.Matches(salinan, @"\(SALINAN\) Tj").Count);
    }

    [Fact]
    public void NamaPanjang_DipecahJadiBeberapaBaris()
    {
        var baris = InvoicePdf.Bungkus("Minyak Goreng Kemasan Pouch Ekonomis Isi Dua Liter Merek Contoh", 9.5, false, 180);

        Assert.True(baris.Count > 1);
        Assert.Equal("Minyak Goreng Kemasan Pouch Ekonomis Isi Dua Liter Merek Contoh", string.Join(" ", baris));
    }

    [Fact]
    public void KataTanpaSpasi_TetapDipotong()
    {
        var baris = InvoicePdf.Bungkus(new string('W', 80), 9.5, false, 100);

        Assert.True(baris.Count > 1);
        Assert.Equal(80, baris.Sum(b => b.Length));
    }

    [Theory]
    [InlineData("Teh – manis", "Teh – manis")]
    [InlineData("Café", "Café")]
    [InlineData("拿铁", "??")]
    [InlineData("a\tb", "a b")]
    public void WinAnsi_HurufDiLuarLatinJadiTandaTanya(string masuk, string keluar)
    {
        Assert.Equal(keluar, WinAnsi.Rapikan(masuk));
    }

    [Fact]
    public void WinAnsi_HurufKhususDitulisOktal()
    {
        Assert.Equal(@"Teh \226 manis \\ \(x\)", WinAnsi.Literal("Teh – manis \\ (x)"));
    }

    [Theory]
    [InlineData("PJ/TC/2026/12/0042", "Invoice PJ-TC-2026-12-0042")]
    [InlineData("PJ:1", "Invoice PJ-1")]
    public void NamaBerkas_TanpaHurufTerlarang(string nomor, string nama)
    {
        Assert.Equal(nama, InvoicePdfWindows.NamaBerkas(nomor));
    }
}

public class StrukRiwayatTests
{
    private static NotaRiwayat Nota(string jenis, string diskonNota = "0", string? statusBayar = null) => new(
        7, "PJ/TC/2026/12/0042", "30000.00", diskonNota, "3300.00", "0.00", "33300.00", jenis, "POSTED",
        DateTimeOffset.Parse("2026-12-24T07:05:00Z"), DateTimeOffset.Parse("2026-12-24T07:05:00Z"), null,
        [new BarisRiwayat("Kopi", "2.0000", "pcs", "15000.00", "27000.00", "3000.00")],
        jenis == "KREDIT" ? "Budi" : null, statusBayar, "Gudang Depan");

    [Fact]
    public void Tunai_SalinanTanpaKasirDanPelanggan()
    {
        var struk = new NotaRiwayatViewModel(Nota("TUNAI")).KeStruk("Toko Contoh", "Ruang Cadangan");

        Assert.True(struk.Salinan);
        Assert.Null(struk.Kasir);
        Assert.Null(struk.Pelanggan);
        Assert.Equal("Gudang Depan", struk.Ruang);
        Assert.Equal(new[] { ("Dibayar", "Rp 33.300") }, struk.Pembayaran);
        Assert.DoesNotContain(struk.Kepala, k => k.Judul == "Kasir");
    }

    [Fact]
    public void Barang_MenampilkanDiskonBaris()
    {
        var barang = Assert.Single(new NotaRiwayatViewModel(Nota("TUNAI")).KeStruk("T", "R").Barang);

        Assert.Equal(new BarisStruk("Kopi (diskon Rp 3.000)", "2 pcs", "15.000", "27.000"), barang);
    }

    [Fact]
    public void Bon_MenyebutPelangganDanStatusBayar()
    {
        var struk = new NotaRiwayatViewModel(Nota("KREDIT", statusBayar: "SEBAGIAN")).KeStruk("T", "R");

        Assert.Equal("Budi", struk.Pelanggan);
        Assert.Contains(("Pelanggan", "Budi"), struk.Kepala);
        Assert.Contains(("Status", "Dibayar sebagian"), struk.Pembayaran);
    }

    [Theory]
    [InlineData("TUNAI", null, StatusBayar.Lunas)]
    [InlineData("KREDIT", "BELUM", StatusBayar.Belum)]
    [InlineData("KREDIT", "SEBAGIAN", StatusBayar.Sebagian)]
    [InlineData("KREDIT", "LUNAS", StatusBayar.Lunas)]
    public void StatusBayar_DariServer(string jenis, string? status, StatusBayar harapan)
    {
        var struk = new NotaRiwayatViewModel(Nota(jenis, statusBayar: status)).KeStruk("T", "R");

        Assert.Equal(harapan, struk.Status);
        Assert.Equal(33_300, struk.NilaiTotal);
    }

    [Fact]
    public void DiskonNota_MasukRincian()
    {
        var struk = new NotaRiwayatViewModel(Nota("TUNAI", diskonNota: "2500.00")).KeStruk("T", "R");

        Assert.Contains(("Diskon nota", "−Rp 2.500"), struk.Rincian);
    }
}
