using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace GRANDEX.Services;

[JsonConverter(typeof(JsonStringEnumConverter<UkuranKertas>))]
public enum UkuranKertas { Otomatis, Mm58, Mm80 }

/// <summary>Status pelunasan nota, dicap di invoice.</summary>
public enum StatusBayar { Lunas, Sebagian, Belum }

/// <summary>Identitas penjual di kop invoice. Semuanya boleh kosong.</summary>
public record IdentitasUsaha(string? Alamat, string? Telepon, string? Npwp);

/// <summary>Isi struk dan invoice yang sudah siap cetak; semua angka sudah diformat.</summary>
/// <param name="Kasir">null kalau tidak diketahui, misalnya nota lama yang dicetak ulang dari riwayat.</param>
/// <param name="Pelanggan">Hanya untuk nota BON.</param>
/// <param name="NilaiTotal">Total sebagai angka, untuk terbilang di invoice.</param>
/// <param name="Salinan">Dicetak ulang dari riwayat, bukan struk asli di meja kasir.</param>
public record Struk(
    string Toko, string Ruang, string Nomor, string Waktu, string? Kasir, string? Pelanggan,
    IReadOnlyList<BarisStruk> Barang, IReadOnlyList<(string Judul, string Nilai)> Rincian,
    string Total, IReadOnlyList<(string Judul, string Nilai)> Pembayaran,
    decimal NilaiTotal, StatusBayar Status, bool Salinan = false)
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
        // Tidak pernah melebihi jangkauan printer, supaya angka di tepi kanan tidak terpotong.
        var lebar = Math.Min(cetak.Width, (kertas == UkuranKertas.Mm58 ? Cetak58 : Cetak80) * Mm);
        var kolom = MuatKolom(lebar / Mm);
        var ukuran = kolom ? 11 : 9.5;
        var dokumen = new FlowDocument
        {
            PageWidth = halaman.Width,
            PageHeight = halaman.Height,
            PagePadding = new Thickness(cetak.Left, cetak.Top, Math.Max(0, halaman.Width - cetak.Left - lebar),
                Math.Max(0, halaman.Height - cetak.Bottom)),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Segoe UI"), // Lebih ramping dari Poppins, jadi muat di kertas 58 mm.
            FontSize = ukuran,
            Foreground = Brushes.Black, // Printer termal hanya hitam; abu-abu jadi bintik.
            TextAlignment = TextAlignment.Left
        };

        dokumen.Blocks.Add(Teks(struk.Toko, TextAlignment.Center, ukuran * (kolom ? 1.5 : 1.3), tebal: true));
        dokumen.Blocks.Add(Teks(struk.Ruang, TextAlignment.Center, ukuran));
        if (struk.Salinan) dokumen.Blocks.Add(Teks("SALINAN", TextAlignment.Center, ukuran, tebal: true));
        dokumen.Blocks.Add(Garis());
        if (kolom)
            dokumen.Blocks.Add(DuaKolom(lebar, struk.Kepala));
        else
            dokumen.Blocks.Add(Teks(string.Join("\n", struk.Kepala.Select((k, i) => i < 2 ? k.Nilai : $"{k.Judul}: {k.Nilai}")),
                TextAlignment.Left, ukuran));
        dokumen.Blocks.Add(Garis());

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
        var total = DuaKolom(lebar, [("Total", struk.Total)]);
        total.FontSize = ukuran * (kolom ? 1.5 : 1.3);
        total.FontWeight = FontWeights.Bold;
        dokumen.Blocks.Add(total);
        dokumen.Blocks.Add(DuaKolom(lebar, struk.Pembayaran));
        dokumen.Blocks.Add(Garis());
        dokumen.Blocks.Add(Teks("Terima kasih", TextAlignment.Center, ukuran));
        return dokumen;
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

    private static Table DuaKolom(double lebar, IEnumerable<(string Judul, string Nilai)> baris)
    {
        var tabel = Tabel(lebar, 0.45, 0.55);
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
