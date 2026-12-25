using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging;

namespace GRANDEX.Services;

public interface IInvoicePdf
{
    /// <summary>Simpan invoice A4 sebagai PDF, lalu buka di aplikasi PDF bawaan Windows.</summary>
    /// <exception cref="InvoiceException">Berkas gagal ditulis.</exception>
    Task<InvoiceTersimpan> SimpanAsync(Struk struk);
}

/// <param name="Dibuka">false kalau tidak ada aplikasi yang bisa membuka PDF; berkasnya tetap tersimpan.</param>
public record InvoiceTersimpan(string Berkas, bool Dibuka);

/// <summary>Kegagalan menyimpan invoice. Message aman ditampilkan ke kasir.</summary>
public class InvoiceException(string pesan, Exception? sebab = null) : Exception(pesan, sebab);

/// <summary>Menyimpan invoice ke Documents\GRANDEX\Invoice, satu berkas per nomor nota.</summary>
public class InvoicePdfWindows(ILogger<InvoicePdfWindows> log) : IInvoicePdf
{
    public static string FolderBawaan => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GRANDEX", "Invoice");

    public async Task<InvoiceTersimpan> SimpanAsync(Struk struk)
    {
        var isi = await Task.Run(() => InvoicePdf.Buat(struk, DateTimeOffset.UtcNow));
        var berkas = await Task.Run(() => Tulis(isi, NamaBerkas(struk.Nomor)));
        try
        {
            Process.Start(new ProcessStartInfo(berkas) { UseShellExecute = true })?.Dispose();
            return new InvoiceTersimpan(berkas, true);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new InvoiceTersimpan(berkas, false);
        }
    }

    /// <summary>Nomor nota memuat garis miring, yang tidak boleh ada di nama berkas.</summary>
    public static string NamaBerkas(string nomor)
    {
        var tidakBoleh = Path.GetInvalidFileNameChars();
        return "Invoice " + new string([.. nomor.Select(c => tidakBoleh.Contains(c) ? '-' : c)]);
    }

    private string Tulis(byte[] isi, string nama)
    {
        try
        {
            Directory.CreateDirectory(FolderBawaan);
            var berkas = Path.Combine(FolderBawaan, nama + ".pdf");
            try
            {
                File.WriteAllBytes(berkas, isi);
            }
            catch (IOException)
            {
                // Invoice yang sama masih terbuka di aplikasi PDF dan berkasnya terkunci: simpan di sebelahnya.
                berkas = Path.Combine(FolderBawaan, $"{nama} ({DateTime.Now:HHmmss}).pdf");
                File.WriteAllBytes(berkas, isi);
            }
            return berkas;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogError(e, "Invoice gagal disimpan ke {Folder}", FolderBawaan);
            throw new InvoiceException("Invoice gagal disimpan ke folder Documents. " + e.Message, e);
        }
    }
}

/// <summary>
/// Menyusun invoice A4 sebagai PDF 1.4 tanpa pustaka luar, jadi tetap jalan di Windows 7.
/// Hurufnya Helvetica bawaan setiap pembaca PDF, dengan pengodean WinAnsi; huruf di luar
/// Latin tampil sebagai "?".
/// </summary>
public static class InvoicePdf
{
    private const double Lebar = 595.28, Tinggi = 841.89; // A4 dalam point.
    private const double Tepi = 48, TepiBawah = 64;
    private const double Isi = Lebar - 2 * Tepi;

    // Kolom tabel barang: No, Barang, Jumlah, Harga, Subtotal.
    private const double KolNo = 26, KolJumlah = 84, KolHarga = 92, KolSubtotal = 100;
    private const double KolBarang = Isi - KolNo - KolJumlah - KolHarga - KolSubtotal;
    private const double Ukuran = 9.5, Baris = 13, Sel = 6;

    public static byte[] Buat(Struk struk, DateTimeOffset dicetak)
    {
        var halaman = new List<Halaman> { new() };
        var h = halaman[0];
        var y = Kop(h, struk);
        y = KepalaTabel(h, y);

        for (var i = 0; i < struk.Barang.Count; i++)
        {
            var barang = struk.Barang[i];
            var nama = Bungkus(barang.Nama, Ukuran, false, KolBarang - 2 * Sel);
            var tinggi = nama.Count * Baris + 2 * Sel;
            if (y + tinggi > Tinggi - TepiBawah)
            {
                halaman.Add(h = new Halaman());
                y = KepalaTabel(h, Tepi);
            }

            var dasar = y + Sel + Ukuran;
            var x = Tepi;
            h.Teks(x + Sel, dasar, (i + 1).ToString(CultureInfo.InvariantCulture), Ukuran, warna: 0.45);
            x += KolNo;
            for (var b = 0; b < nama.Count; b++) h.Teks(x + Sel, dasar + b * Baris, nama[b], Ukuran);
            x += KolBarang;
            h.Teks(x + KolJumlah - Sel, dasar, barang.Jumlah, Ukuran, rata: Rata.Kanan);
            x += KolJumlah;
            h.Teks(x + KolHarga - Sel, dasar, barang.Harga, Ukuran, rata: Rata.Kanan);
            x += KolHarga;
            h.Teks(x + KolSubtotal - Sel, dasar, barang.Subtotal, Ukuran, rata: Rata.Kanan);
            y += tinggi;
            h.Garis(Tepi, y, Lebar - Tepi, y, 0.85);
        }

        // Ringkasan tidak dipotong di tengah: pindah halaman kalau tidak muat seluruhnya.
        var tinggiRingkasan = 24 + struk.Rincian.Count * 16 + 30 + struk.Pembayaran.Count * 15;
        if (y + tinggiRingkasan > Tinggi - TepiBawah)
        {
            halaman.Add(h = new Halaman());
            y = Tepi;
        }
        Ringkasan(h, y + 16, struk);

        for (var i = 0; i < halaman.Count; i++)
        {
            var p = halaman[i];
            var dasar = Tinggi - 36;
            p.Garis(Tepi, dasar - 14, Lebar - Tepi, dasar - 14, 0.85);
            p.Teks(Tepi, dasar, $"{struk.Nomor} · dicetak {Waktu.Label(dicetak)}", 8, warna: 0.45);
            p.Teks(Lebar - Tepi, dasar, $"Halaman {i + 1} dari {halaman.Count}", 8, warna: 0.45, rata: Rata.Kanan);
        }

        return Dokumen(halaman, "Invoice " + struk.Nomor, dicetak);
    }

    /// <returns>Posisi y di bawah kop.</returns>
    private static double Kop(Halaman h, Struk struk)
    {
        const double logo = 48;
        var x = Tepi;
        if (Logo.Ada)
        {
            h.Gambar(Tepi, Tepi - 2, logo, logo);
            x += logo + 12;
        }
        h.Teks(x, Tepi + 18, struk.Toko, 18, tebal: true);
        h.Teks(x, Tepi + 36, struk.Ruang, 10, warna: 0.4);
        // Nomor dan waktu nota menempel di bawah judul, seperti kop surat.
        h.Teks(Lebar - Tepi, Tepi + 16, "INVOICE", 22, tebal: true, rata: Rata.Kanan);
        h.Teks(Lebar - Tepi, Tepi + 32, struk.Nomor, 9.5, tebal: true, rata: Rata.Kanan);
        h.Teks(Lebar - Tepi, Tepi + 45, struk.Waktu, 9, warna: 0.4, rata: Rata.Kanan);

        var y = Tepi + 56;
        h.Garis(Tepi, y, Lebar - Tepi, y, 0.2, tebal: 1);

        // Sisa kepala nota (kasir, pelanggan) berjajar di bawah garis; nota tanpa keduanya langsung ke tabel.
        var kepala = struk.Kepala.Where(k => k.Nilai != struk.Nomor && k.Nilai != struk.Waktu).ToList();
        if (kepala.Count == 0) return y + 18;
        var lebarKolom = Isi / 3;
        var tinggi = 0;
        for (var i = 0; i < kepala.Count; i++)
        {
            var kiri = Tepi + i * lebarKolom;
            h.Teks(kiri, y + 22, kepala[i].Judul.ToUpperInvariant(), 7.5, tebal: true, warna: 0.45);
            var nilai = Bungkus(kepala[i].Nilai, 10, false, lebarKolom - 12);
            for (var b = 0; b < nilai.Count; b++) h.Teks(kiri, y + 37 + b * 13, nilai[b], 10);
            tinggi = Math.Max(tinggi, nilai.Count);
        }
        return y + 37 + tinggi * 13 + 14;
    }

    private static double KepalaTabel(Halaman h, double y)
    {
        const double tinggi = 22;
        h.Kotak(Tepi, y, Isi, tinggi, 0.94);
        var dasar = y + 14.5;
        var x = Tepi;
        h.Teks(x + Sel, dasar, "No", 8.5, tebal: true, warna: 0.3);
        x += KolNo;
        h.Teks(x + Sel, dasar, "Barang", 8.5, tebal: true, warna: 0.3);
        x += KolBarang;
        h.Teks(x + KolJumlah - Sel, dasar, "Jumlah", 8.5, tebal: true, warna: 0.3, rata: Rata.Kanan);
        x += KolJumlah;
        h.Teks(x + KolHarga - Sel, dasar, "Harga (Rp)", 8.5, tebal: true, warna: 0.3, rata: Rata.Kanan);
        x += KolHarga;
        h.Teks(x + KolSubtotal - Sel, dasar, "Subtotal (Rp)", 8.5, tebal: true, warna: 0.3, rata: Rata.Kanan);
        return y + tinggi;
    }

    private static void Ringkasan(Halaman h, double y, Struk struk)
    {
        const double lebar = 250;
        var kiri = Lebar - Tepi - lebar;
        var kanan = Lebar - Tepi;
        h.Teks(Tepi, y + 10, "Terima kasih atas pembelian Anda.", 9.5, warna: 0.4);

        foreach (var (judul, nilai) in struk.Rincian)
        {
            y += 16;
            h.Teks(kiri, y, judul, 9.5, warna: 0.3);
            h.Teks(kanan, y, nilai, 9.5, rata: Rata.Kanan);
        }
        y += 10;
        h.Garis(kiri, y, kanan, y, 0.2, tebal: 1);
        y += 20;
        h.Teks(kiri, y, "Total", 13, tebal: true);
        h.Teks(kanan, y, struk.Total, 13, tebal: true, rata: Rata.Kanan);
        y += 6;
        foreach (var (judul, nilai) in struk.Pembayaran)
        {
            y += 15;
            h.Teks(kiri, y, judul, 9, warna: 0.45);
            h.Teks(kanan, y, nilai, 9, warna: 0.3, rata: Rata.Kanan);
        }
    }

    // ---------- Ukuran huruf ----------

    /// <summary>
    /// Lebar huruf diambil dari Arial, yang ukurannya sama persis dengan Helvetica,
    /// supaya angka bisa rata kanan dan nama panjang bisa dipecah ke baris berikutnya.
    /// </summary>
    private static class Metrik
    {
        private static readonly GlyphTypeface? Biasa = Muat(FontWeights.Normal);
        private static readonly GlyphTypeface? Tebal = Muat(FontWeights.Bold);
        private static readonly Dictionary<(char, bool), double> Simpanan = [];

        private static GlyphTypeface? Muat(FontWeight berat) =>
            new Typeface(new FontFamily("Arial"), FontStyles.Normal, berat, FontStretches.Normal)
                .TryGetGlyphTypeface(out var huruf) ? huruf : null;

        public static double Ukur(string teks, double ukuran, bool tebal)
        {
            double total = 0;
            lock (Simpanan)
                foreach (var c in teks)
                {
                    if (!Simpanan.TryGetValue((c, tebal), out var lebar))
                        Simpanan[(c, tebal)] = lebar = LebarHuruf(c, tebal ? Tebal : Biasa);
                    total += lebar;
                }
            return total * ukuran;
        }

        private static double LebarHuruf(char c, GlyphTypeface? huruf) =>
            huruf is not null && huruf.CharacterToGlyphMap.TryGetValue(c, out var glyph)
                ? huruf.AdvanceWidths[glyph]
                : 0.56; // Arial tidak terpasang: kira-kira lebar rata-rata Helvetica.
    }

    /// <summary>Pecah teks per kata supaya muat di <paramref name="lebar"/>; kata yang terlalu panjang dipotong.</summary>
    internal static List<string> Bungkus(string teks, double ukuran, bool tebal, double lebar)
    {
        teks = WinAnsi.Rapikan(teks);
        var hasil = new List<string>();
        var baris = "";
        foreach (var kata in teks.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var calon = baris.Length == 0 ? kata : baris + " " + kata;
            if (Metrik.Ukur(calon, ukuran, tebal) <= lebar)
            {
                baris = calon;
                continue;
            }
            if (baris.Length > 0) hasil.Add(baris);
            baris = kata;
            while (Metrik.Ukur(baris, ukuran, tebal) > lebar && baris.Length > 1)
            {
                var potong = baris.Length - 1;
                while (potong > 1 && Metrik.Ukur(baris[..potong], ukuran, tebal) > lebar) potong--;
                hasil.Add(baris[..potong]);
                baris = baris[potong..];
            }
        }
        if (baris.Length > 0 || hasil.Count == 0) hasil.Add(baris);
        return hasil;
    }

    // ---------- Logo ----------

    /// <summary>Logo kop, diperkecil lalu dipecah jadi warna RGB dan kanal transparansi untuk PDF.</summary>
    private static class Logo
    {
        private const int Piksel = 200; // ±300 dpi di ukuran cetak 48 pt; tajam, berkas tetap kecil.

        private static readonly (int Lebar, int Tinggi, byte[] Rgb, byte[] Alfa)? Data = Muat();

        public static bool Ada => Data is not null;
        public static (int Lebar, int Tinggi, byte[] Rgb, byte[] Alfa) Isi => Data!.Value;

        private static (int, int, byte[], byte[])? Muat()
        {
            using var stream = typeof(InvoicePdf).Assembly.GetManifestResourceStream("GRANDEX.Logo.png");
            if (stream is null) return null;
            try
            {
                BitmapSource gambar = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                var skala = Math.Min(1, (double)Piksel / Math.Max(gambar.PixelWidth, gambar.PixelHeight));
                if (skala < 1) gambar = new TransformedBitmap(gambar, new ScaleTransform(skala, skala));
                gambar = new FormatConvertedBitmap(gambar, PixelFormats.Bgra32, null, 0);

                int lebar = gambar.PixelWidth, tinggi = gambar.PixelHeight;
                var bgra = new byte[lebar * tinggi * 4];
                gambar.CopyPixels(bgra, lebar * 4, 0);
                var rgb = new byte[lebar * tinggi * 3];
                var alfa = new byte[lebar * tinggi];
                for (var i = 0; i < lebar * tinggi; i++)
                {
                    rgb[i * 3] = bgra[i * 4 + 2];
                    rgb[i * 3 + 1] = bgra[i * 4 + 1];
                    rgb[i * 3 + 2] = bgra[i * 4];
                    alfa[i] = bgra[i * 4 + 3];
                }
                return (lebar, tinggi, Kompres(rgb), Kompres(alfa));
            }
            catch (Exception e) when (e is NotSupportedException or FileFormatException or InvalidOperationException)
            {
                return null; // Invoice tetap jadi, hanya tanpa logo.
            }
        }

        private static byte[] Kompres(byte[] data)
        {
            using var hasil = new MemoryStream();
            using (var zlib = new ZLibStream(hasil, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(data, 0, data.Length);
            return hasil.ToArray();
        }
    }

    // ---------- Halaman & berkas PDF ----------

    private enum Rata { Kiri, Kanan }

    /// <summary>Isi satu halaman sebagai operator PDF. Koordinat diukur dari kiri atas, seperti di layar.</summary>
    private sealed class Halaman
    {
        private readonly StringBuilder _isi = new();
        public string Isi => _isi.ToString();
        public bool PakaiLogo { get; private set; }

        /// <param name="warna">Tingkat abu-abu, 0 hitam sampai 1 putih.</param>
        public void Teks(double x, double dasar, string teks, double ukuran, bool tebal = false, double warna = 0.1,
            Rata rata = Rata.Kiri)
        {
            teks = WinAnsi.Rapikan(teks);
            if (rata == Rata.Kanan) x -= Metrik.Ukur(teks, ukuran, tebal);
            _isi.Append(CultureInfo.InvariantCulture,
                $"BT {Angka(warna)} g /{(tebal ? "F2" : "F1")} {Angka(ukuran)} Tf {Angka(x)} {Angka(Tinggi - dasar)} Td ");
            _isi.Append('(').Append(WinAnsi.Literal(teks)).Append(") Tj ET\n");
        }

        public void Garis(double x1, double y1, double x2, double y2, double warna, double tebal = 0.5) =>
            _isi.Append(CultureInfo.InvariantCulture,
                $"{Angka(warna)} G {Angka(tebal)} w {Angka(x1)} {Angka(Tinggi - y1)} m {Angka(x2)} {Angka(Tinggi - y2)} l S\n");

        public void Kotak(double x, double y, double lebar, double tinggi, double warna) =>
            _isi.Append(CultureInfo.InvariantCulture,
                $"{Angka(warna)} g {Angka(x)} {Angka(Tinggi - y - tinggi)} {Angka(lebar)} {Angka(tinggi)} re f\n");

        public void Gambar(double x, double y, double lebar, double tinggi)
        {
            PakaiLogo = true;
            _isi.Append(CultureInfo.InvariantCulture,
                $"q {Angka(lebar)} 0 0 {Angka(tinggi)} {Angka(x)} {Angka(Tinggi - y - tinggi)} cm /Logo Do Q\n");
        }
    }

    private static string Angka(double n) => n.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Satu objek PDF: kamus, dan isi stream kalau ada.</summary>
    private sealed record Objek(string Kamus, byte[]? Stream = null);

    private static byte[] Dokumen(IReadOnlyList<Halaman> halaman, string judul, DateTimeOffset dibuat)
    {
        // Nomor objek: 1 katalog, 2 daftar halaman, 3-4 huruf, 5 info, 6-7 logo, lalu sepasang halaman+isi per halaman.
        const int pertama = 8;
        var objek = new List<Objek>
        {
            new("<< /Type /Catalog /Pages 2 0 R >>"),
            new($"<< /Type /Pages /Count {halaman.Count} /Kids [{string.Join(" ", halaman.Select((_, i) => $"{pertama + 2 * i} 0 R"))}] >>"),
            new("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            new("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            new($"<< /Title ({WinAnsi.Literal(WinAnsi.Rapikan(judul))}) /Producer (GRANDEX) " +
                $"/CreationDate (D:{dibuat.UtcDateTime:yyyyMMddHHmmss}Z) >>"),
        };
        if (Logo.Ada)
        {
            var (lebar, tinggi, rgb, alfa) = Logo.Isi;
            objek.Add(new($"<< /Type /XObject /Subtype /Image /Width {lebar} /Height {tinggi} /ColorSpace /DeviceRGB " +
                          $"/BitsPerComponent 8 /Filter /FlateDecode /SMask 7 0 R /Length {rgb.Length} >>", rgb));
            objek.Add(new($"<< /Type /XObject /Subtype /Image /Width {lebar} /Height {tinggi} /ColorSpace /DeviceGray " +
                          $"/BitsPerComponent 8 /Filter /FlateDecode /Length {alfa.Length} >>", alfa));
        }
        else
        {
            // Nomor objek tetap sama, supaya rujukan halaman tidak bergeser.
            objek.Add(new("null"));
            objek.Add(new("null"));
        }

        for (var i = 0; i < halaman.Count; i++)
        {
            var isi = Encoding.ASCII.GetBytes(halaman[i].Isi);
            var logo = halaman[i].PakaiLogo ? " /XObject << /Logo 6 0 R >>" : "";
            objek.Add(new($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Angka(Lebar)} {Angka(Tinggi)}] " +
                          $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >>{logo} >> /Contents {pertama + 1 + 2 * i} 0 R >>"));
            objek.Add(new($"<< /Length {isi.Length} >>", isi));
        }

        using var keluaran = new MemoryStream();
        void Tulis(string s) => keluaran.Write(Encoding.Latin1.GetBytes(s));

        Tulis("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        var posisi = new long[objek.Count];
        for (var i = 0; i < objek.Count; i++)
        {
            posisi[i] = keluaran.Position;
            Tulis($"{i + 1} 0 obj\n{objek[i].Kamus}\n");
            if (objek[i].Stream is { } stream)
            {
                Tulis("stream\n");
                keluaran.Write(stream);
                Tulis("\nendstream\n");
            }
            Tulis("endobj\n");
        }
        var xref = keluaran.Position;
        var tabel = new StringBuilder($"xref\n0 {objek.Count + 1}\n0000000000 65535 f \n");
        foreach (var p in posisi) tabel.Append(CultureInfo.InvariantCulture, $"{p:D10} 00000 n \n");
        Tulis(tabel.ToString());
        Tulis($"trailer\n<< /Size {objek.Count + 1} /Root 1 0 R /Info 5 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return keluaran.ToArray();
    }
}

/// <summary>Pengodean WinAnsi (Windows-1252), yang dipahami huruf bawaan PDF tanpa menyematkan berkas huruf.</summary>
internal static class WinAnsi
{
    /// <summary>Huruf 0x80–0x9F di Windows-1252; sisanya sama dengan Latin-1.</summary>
    private static readonly Dictionary<char, byte> Khusus = new()
    {
        ['€'] = 0x80, ['‚'] = 0x82, ['ƒ'] = 0x83, ['„'] = 0x84, ['…'] = 0x85, ['†'] = 0x86, ['‡'] = 0x87,
        ['ˆ'] = 0x88, ['‰'] = 0x89, ['Š'] = 0x8A, ['‹'] = 0x8B, ['Œ'] = 0x8C, ['Ž'] = 0x8E, ['‘'] = 0x91,
        ['’'] = 0x92, ['“'] = 0x93, ['”'] = 0x94, ['•'] = 0x95, ['–'] = 0x96, ['—'] = 0x97, ['˜'] = 0x98,
        ['™'] = 0x99, ['š'] = 0x9A, ['›'] = 0x9B, ['œ'] = 0x9C, ['ž'] = 0x9E, ['Ÿ'] = 0x9F,
    };

    /// <summary>Ganti huruf yang tidak ada di WinAnsi dengan padanan terdekat, atau "?".</summary>
    public static string Rapikan(string teks)
    {
        var hasil = new StringBuilder(teks.Length);
        foreach (var c in teks)
            hasil.Append(c switch
            {
                '\u2212' => '-', // tanda minus
                '\t' or '\r' or '\n' or '\u00a0' or '\u202f' => ' ',
                _ when (c >= ' ' && c <= '~') || (c >= '\u00a1' && c <= '\u00ff') || Khusus.ContainsKey(c) => c,
                _ => '?',
            });
        return hasil.ToString();
    }

    /// <summary>Isi string literal PDF: tanda kurung dan garis miring terbalik di-escape, byte non-ASCII ditulis oktal.</summary>
    public static string Literal(string teks)
    {
        var hasil = new StringBuilder(teks.Length);
        foreach (var c in teks)
        {
            var b = Khusus.TryGetValue(c, out var k) ? k : (byte)c;
            if (b is (byte)'(' or (byte)')' or (byte)'\\') hasil.Append('\\').Append((char)b);
            else if (b is < 32 or > 126) hasil.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            else hasil.Append((char)b);
        }
        return hasil.ToString();
    }
}
