using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace GRANDEX.Services;

[JsonConverter(typeof(JsonStringEnumConverter<UkuranKertas>))]
public enum UkuranKertas { Otomatis, Mm58, Mm80 }

/// <summary>Isi struk dan invoice yang sudah siap cetak; semua angka sudah diformat.</summary>
/// <param name="Kasir">null kalau tidak diketahui, misalnya nota lama yang dicetak ulang dari riwayat.</param>
/// <param name="Pelanggan">Hanya untuk nota BON.</param>
/// <param name="Salinan">Dicetak ulang dari riwayat, bukan struk asli di meja kasir.</param>
public record Struk(
    string Toko, string Ruang, string Nomor, string Waktu, string? Kasir, string? Pelanggan,
    IReadOnlyList<BarisStruk> Barang, IReadOnlyList<(string Judul, string Nilai)> Rincian,
    string Total, IReadOnlyList<(string Judul, string Nilai)> Pembayaran, bool Salinan = false)
{
    /// <summary>Baris kepala nota yang terisi, berurutan.</summary>
    public IReadOnlyList<(string Judul, string Nilai)> Kepala =>
    [
        ("No. nota", Nomor), ("Waktu", Waktu),
        .. Kasir is null ? Array.Empty<(string, string)>() : [("Kasir", Kasir)],
        .. Pelanggan is null ? Array.Empty<(string, string)>() : [("Pelanggan", Pelanggan)],
    ];
}

/// <summary>Harga dan subtotal tanpa "Rp" supaya kolomnya ringkas.</summary>
public record BarisStruk(string Nama, string Jumlah, string Harga, string Subtotal);

/// <summary>Bukti uang pelunasan BON yang diterima kasir; semua angka sudah diformat.</summary>
/// <param name="Kasir">null kalau draftnya dibuat orang lain, karena server hanya menyimpan nomor idnya.</param>
/// <param name="Alokasi">Nota BON yang dibayar beserta bagiannya; bisa kosong kalau semuanya titipan.</param>
/// <param name="Titipan">Uang yang belum dialokasikan ke nota mana pun; null kalau tidak ada.</param>
/// <param name="Catatan">Misalnya bahwa pelunasannya masih menunggu disahkan.</param>
public record Kuitansi(
    string Toko, string Ruang, string Nomor, string Waktu, string? Kasir, string Pelanggan, string Metode,
    string? NoReferensi, IReadOnlyList<(string Nota, string Jumlah)> Alokasi, string? Titipan, string Jumlah,
    string? Catatan)
{
    public IReadOnlyList<(string Judul, string Nilai)> Kepala =>
    [
        ("No. kuitansi", Nomor), ("Waktu", Waktu),
        .. Kasir is null ? Array.Empty<(string, string)>() : [("Kasir", Kasir)],
        ("Diterima dari", Pelanggan), ("Cara bayar", Metode),
        .. NoReferensi is null ? Array.Empty<(string, string)>() : [("No. referensi", NoReferensi)],
    ];
}

/// <summary>
/// Menyusun struk. Kertas 58 mm: nama barang di satu baris, jumlah dan harga di bawahnya.
/// Kertas 80 mm: tabel empat kolom. Di kertas lebih lebar, struk menempel di kiri atas.
/// </summary>
public static class DokumenStruk
{
    /// <summary>Lebar area cetak baku printer termal, dalam milimeter.</summary>
    private const double Cetak58 = 48, Cetak80 = 72;

    private const double Mm = 96 / 25.4;

    /// <summary>Susunan 80 mm butuh ruang; di bawah lebar ini kolomnya berdesakan.</summary>
    public static bool MuatKolom(double lebarMm) => lebarMm >= 64;

    /// <param name="cetak">Bagian halaman yang bisa dijangkau kepala printer.</param>
    public static FlowDocument Buat(Struk struk, UkuranKertas kertas, Size halaman, Rect cetak)
    {
        var (dokumen, lebar, kolom) = Lembar(kertas, halaman, cetak);
        var ukuran = dokumen.FontSize;
        TambahKepala(dokumen, lebar, kolom, struk.Toko, struk.Ruang, struk.Salinan ? "SALINAN" : null, struk.Kepala);

        if (kolom) dokumen.Blocks.Add(TabelBarang(lebar, struk.Barang));
        else
            foreach (var barang in struk.Barang)
            {
                var nama = Teks(barang.Nama, TextAlignment.Left, ukuran);
                nama.KeepWithNext = true;
                dokumen.Blocks.Add(nama);
                dokumen.Blocks.Add(DuaKolom(lebar, [($"{barang.Jumlah} × {barang.Harga}", barang.Subtotal)]));
            }
        dokumen.Blocks.Add(Garis());

        dokumen.Blocks.Add(DuaKolom(lebar, struk.Rincian));
        dokumen.Blocks.Add(JumlahBesar(lebar, kolom, ukuran, "Total", struk.Total));
        dokumen.Blocks.Add(DuaKolom(lebar, struk.Pembayaran));
        dokumen.Blocks.Add(Garis());
        dokumen.Blocks.Add(Teks("Terima kasih", TextAlignment.Center, ukuran));
        return dokumen;
    }

    /// <summary>Kuitansi pelunasan BON, dengan susunan kertas yang sama seperti struk.</summary>
    /// <param name="cetak">Bagian halaman yang bisa dijangkau kepala printer.</param>
    public static FlowDocument BuatKuitansi(Kuitansi kuitansi, UkuranKertas kertas, Size halaman, Rect cetak)
    {
        var (dokumen, lebar, kolom) = Lembar(kertas, halaman, cetak);
        var ukuran = dokumen.FontSize;
        TambahKepala(dokumen, lebar, kolom, kuitansi.Toko, kuitansi.Ruang, "KUITANSI PELUNASAN BON", kuitansi.Kepala);

        if (kuitansi.Alokasi.Count > 0)
        {
            dokumen.Blocks.Add(Teks("Untuk nota", TextAlignment.Left, ukuran, tebal: true));
            // Nomor nota panjang; di kertas 58 mm jumlahnya turun ke baris sendiri supaya nomornya tidak terpenggal.
            if (kolom) dokumen.Blocks.Add(DuaKolom(lebar, kuitansi.Alokasi, 0.65));
            else
                foreach (var (nota, jumlah) in kuitansi.Alokasi)
                {
                    var nomor = Teks(nota, TextAlignment.Left, ukuran);
                    nomor.KeepWithNext = true;
                    dokumen.Blocks.Add(nomor);
                    dokumen.Blocks.Add(Teks(jumlah, TextAlignment.Right, ukuran));
                }
        }
        if (kuitansi.Titipan is { } titipan) dokumen.Blocks.Add(DuaKolom(lebar, [("Titipan", titipan)]));
        if (kuitansi.Alokasi.Count > 0 || kuitansi.Titipan is not null) dokumen.Blocks.Add(Garis());

        dokumen.Blocks.Add(JumlahBesar(lebar, kolom, ukuran, "Diterima", kuitansi.Jumlah));
        dokumen.Blocks.Add(Garis());
        if (kuitansi.Catatan is { } catatan) dokumen.Blocks.Add(Teks(catatan, TextAlignment.Center, ukuran));
        dokumen.Blocks.Add(Teks("Terima kasih", TextAlignment.Center, ukuran));
        return dokumen;
    }

    private static (FlowDocument Dokumen, double Lebar, bool Kolom) Lembar(UkuranKertas kertas, Size halaman, Rect cetak)
    {
        // Tidak pernah melebihi jangkauan printer, supaya angka di tepi kanan tidak terpotong.
        var lebar = Math.Min(cetak.Width, (kertas == UkuranKertas.Mm58 ? Cetak58 : Cetak80) * Mm);
        var kolom = MuatKolom(lebar / Mm);
        return (new FlowDocument
        {
            PageWidth = halaman.Width,
            PageHeight = halaman.Height,
            PagePadding = new Thickness(cetak.Left, cetak.Top, Math.Max(0, halaman.Width - cetak.Left - lebar),
                Math.Max(0, halaman.Height - cetak.Bottom)),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Segoe UI"), // Lebih ramping dari Poppins, jadi muat di kertas 58 mm.
            FontSize = kolom ? 11 : 9.5,
            Foreground = Brushes.Black, // Printer termal hanya hitam; abu-abu jadi bintik.
            TextAlignment = TextAlignment.Left
        }, lebar, kolom);
    }

    private static void TambahKepala(
        FlowDocument dokumen, double lebar, bool kolom, string toko, string ruang, string? judul,
        IReadOnlyList<(string Judul, string Nilai)> kepala)
    {
        var ukuran = dokumen.FontSize;
        dokumen.Blocks.Add(Teks(toko, TextAlignment.Center, ukuran * (kolom ? 1.5 : 1.3), tebal: true));
        dokumen.Blocks.Add(Teks(ruang, TextAlignment.Center, ukuran));
        if (judul is not null) dokumen.Blocks.Add(Teks(judul, TextAlignment.Center, ukuran, tebal: true));
        dokumen.Blocks.Add(Garis());
        if (kolom)
            dokumen.Blocks.Add(DuaKolom(lebar, kepala));
        else
            dokumen.Blocks.Add(Teks(string.Join("\n", kepala.Select((k, i) => i < 2 ? k.Nilai : $"{k.Judul}: {k.Nilai}")),
                TextAlignment.Left, ukuran));
        dokumen.Blocks.Add(Garis());
    }

    private static Table JumlahBesar(double lebar, bool kolom, double ukuran, string judul, string nilai)
    {
        var tabel = DuaKolom(lebar, [(judul, nilai)]);
        tabel.FontSize = ukuran * (kolom ? 1.5 : 1.3);
        tabel.FontWeight = FontWeights.Bold;
        return tabel;
    }

    private static Table TabelBarang(double lebar, IReadOnlyList<BarisStruk> barang)
    {
        var tabel = Tabel(lebar, 0.38, 0.17, 0.20, 0.25);
        var judul = Baris("Barang", "Jml", "Harga", "Subtotal");
        judul.FontWeight = FontWeights.Bold;
        tabel.RowGroups[0].Rows.Add(judul);
        foreach (var b in barang) tabel.RowGroups[0].Rows.Add(Baris(b.Nama, b.Jumlah, b.Harga, b.Subtotal));
        return tabel;
    }

    /// <param name="kiri">Porsi lebar kolom judul.</param>
    private static Table DuaKolom(double lebar, IEnumerable<(string Judul, string Nilai)> baris, double kiri = 0.45)
    {
        var tabel = Tabel(lebar, kiri, 1 - kiri);
        foreach (var (judul, nilai) in baris) tabel.RowGroups[0].Rows.Add(Baris(judul, nilai));
        return tabel;
    }

    /// <param name="bagian">
    /// Porsi lebar tiap kolom, totalnya 1. Dihitung ke lebar tetap karena pembagian Star di FlowDocument
    /// memberi hampir seluruh ruang ke satu kolom saja.
    /// </param>
    private static Table Tabel(double lebar, params double[] bagian)
    {
        var tabel = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        foreach (var b in bagian) tabel.Columns.Add(new TableColumn { Width = new GridLength(b * lebar) });
        tabel.RowGroups.Add(new TableRowGroup());
        return tabel;
    }

    /// <summary>Kolom pertama rata kiri, sisanya rata kanan.</summary>
    private static TableRow Baris(params string[] isi)
    {
        var baris = new TableRow();
        for (var i = 0; i < isi.Length; i++)
            baris.Cells.Add(new TableCell(new Paragraph(new Run(isi[i]))
            {
                Margin = new Thickness(0),
                TextAlignment = i == 0 ? TextAlignment.Left : TextAlignment.Right
            }));
        return baris;
    }

    private static Paragraph Teks(string isi, TextAlignment rata, double ukuran, bool tebal = false) => new(new Run(isi))
    {
        Margin = new Thickness(0),
        TextAlignment = rata,
        FontSize = ukuran,
        FontWeight = tebal ? FontWeights.Bold : FontWeights.Normal
    };

    private static Paragraph Garis() => new()
    {
        Margin = new Thickness(0, 4, 0, 4),
        FontSize = 1,
        BorderBrush = Brushes.Black,
        BorderThickness = new Thickness(0, 1, 0, 0)
    };
}
