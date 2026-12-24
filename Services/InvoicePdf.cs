using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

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
public class InvoicePdfWindows(PengaturanKasir pengaturan, SesiKasir sesi) : IInvoicePdf
{
    public static string FolderBawaan => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GRANDEX", "Invoice");

    public async Task<InvoiceTersimpan> SimpanAsync(Struk struk)
    {
        var identitas = pengaturan.Pilihan.Identitas;
        var pencetak = sesi.User is { } user ? user.NamaLengkap ?? user.Username : null;
        var isi = await Task.Run(() => InvoicePdf.Buat(struk, identitas, pencetak, DateTimeOffset.UtcNow));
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

    private static string Tulis(byte[] isi, string nama)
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
            throw new InvoiceException("Invoice gagal disimpan ke folder Documents. " + e.Message, e);
        }
    }
}

/// <summary>
/// Menyusun invoice A4 sebagai PDF 1.4 tanpa pustaka PDF luar, jadi tetap jalan di Windows 7.
/// Hurufnya Helvetica bawaan setiap pembaca PDF, dengan pengodean WinAnsi; huruf di luar
/// Latin tampil sebagai "?".
/// </summary>
/// <remarks>
/// Yang membuat invoice ini bisa dipertanggungjawabkan bukan tampilannya, karena PDF selalu bisa
/// ditiru, melainkan nomornya yang tercatat di server. Karena itu setiap invoice membawa kode QR
/// berisi nomor nota untuk dicocokkan di menu Riwayat, status pelunasan, terbilang, kolom tanda
/// tangan, dan jejak siapa yang mencetaknya.
/// </remarks>
public static class InvoicePdf
{
    private const double Lebar = 595.28, Tinggi = 841.89; // A4 dalam point.
    private const double Tepi = 44, TepiBawah = 62;
    private const double Isi = Lebar - 2 * Tepi;

    // Kolom tabel barang: No, Barang, Jumlah, Harga, Subtotal.
    private const double KolNo = 28, KolJumlah = 80, KolHarga = 90, KolSubtotal = 100;
    private const double KolBarang = Isi - KolNo - KolJumlah - KolHarga - KolSubtotal;
    private const double Ukuran = 9.5, Baris = 13, Sel = 7, SelTegak = 5.5;

    // Warna mengikuti logo: biru tua, biru muda, dan oranye.
    private static readonly Warna Biru = new(0.106, 0.373, 0.639);
    private static readonly Warna BiruTua = new(0.071, 0.235, 0.408);
    private static readonly Warna BiruMuda = new(0.918, 0.949, 0.984);
    private static readonly Warna Oranye = new(0.949, 0.553, 0.165);
    private static readonly Warna Tinta = Warna.Abu(0.13);
    private static readonly Warna Redup = Warna.Abu(0.42);
    private static readonly Warna Samar = Warna.Abu(0.6);
    private static readonly Warna Garis = Warna.Abu(0.86);
    private static readonly Warna Hijau = new(0.106, 0.522, 0.267);
    private static readonly Warna Merah = new(0.78, 0.165, 0.165);

    /// <param name="pencetak">Pengguna yang mencetak invoice ini; dicatat di kaki halaman.</param>
    public static byte[] Buat(Struk struk, IdentitasUsaha identitas, string? pencetak, DateTimeOffset dicetak)
    {
        var halaman = new List<Halaman>();
        Halaman Baru()
        {
            var h = new Halaman();
            if (struk.Salinan) h.TandaAir("SALINAN");
            h.Kotak(0, 0, Lebar, 5, Biru);
            h.Kotak(Lebar - 150, 0, 150, 5, Oranye);
            halaman.Add(h);
            return h;
        }

        var h = Baru();
        var y = Kop(h, struk, identitas);
        y = KartuPihak(h, y, struk);
        y = KepalaTabel(h, y);

        for (var i = 0; i < struk.Barang.Count; i++)
        {
            var barang = struk.Barang[i];
            var nama = Bungkus(barang.Nama, Ukuran, false, KolBarang - 2 * Sel);
            var tinggi = nama.Count * Baris + 2 * SelTegak;
            if (y + tinggi > Tinggi - TepiBawah)
            {
                h = Baru();
                y = KepalaTabel(h, Tepi);
            }
            if (i % 2 == 1) h.Kotak(Tepi, y, Isi, tinggi, Warna.Abu(0.975));

            var dasar = y + SelTegak + Ukuran - 1;
            var x = Tepi;
            h.Teks(x + Sel, dasar, (i + 1).ToString(CultureInfo.InvariantCulture), Ukuran, warna: Samar);
            x += KolNo;
            for (var b = 0; b < nama.Count; b++) h.Teks(x + Sel, dasar + b * Baris, nama[b], Ukuran, warna: Tinta);
            x += KolBarang;
            h.Teks(x + KolJumlah - Sel, dasar, barang.Jumlah, Ukuran, warna: Tinta, rata: Rata.Kanan);
            x += KolJumlah;
            h.Teks(x + KolHarga - Sel, dasar, barang.Harga, Ukuran, warna: Tinta, rata: Rata.Kanan);
            x += KolHarga;
            h.Teks(x + KolSubtotal - Sel, dasar, barang.Subtotal, Ukuran, tebal: true, warna: Tinta, rata: Rata.Kanan);
            y += tinggi;
            h.Garis(Tepi, y, Lebar - Tepi, y, Garis);
        }

        // Ringkasan, tanda tangan, dan verifikasi tidak dipotong di tengah: pindah halaman kalau tidak muat.
        var terbilang = Bungkus(Terbilang.Rupiah(struk.NilaiTotal), 9.5, false, 236);
        var tinggiRingkasan = Math.Max(struk.Rincian.Count * 16 + 52 + struk.Pembayaran.Count * 15,
            84 + terbilang.Count * 13);
        if (y + 20 + tinggiRingkasan > Tinggi - TepiBawah)
        {
            h = Baru();
            y = Tepi;
        }
        y = Ringkasan(h, y + 20, struk, terbilang);

        // Verifikasi di kiri, dua kolom tanda tangan di kanan, dalam satu baris.
        const double tinggiPenutup = 104, lebarVerifikasi = Isi * 0.48;
        if (y + 22 + tinggiPenutup > Tinggi - TepiBawah)
        {
            h = Baru();
            y = Tepi;
        }
        Verifikasi(h, Tepi, y + 22, lebarVerifikasi, tinggiPenutup, struk);
        TandaTangan(h, Tepi + lebarVerifikasi + 18, y + 22, Isi - lebarVerifikasi - 18, struk);

        var jejak = $"Dibuat oleh sistem GRANDEX · dicetak {(pencetak is null ? "" : "oleh " + pencetak + " ")}" +
                    $"pada {Waktu.Label(dicetak)}";
        for (var i = 0; i < halaman.Count; i++)
        {
            var p = halaman[i];
            var dasar = Tinggi - 30;
            p.Garis(Tepi, dasar - 13, Lebar - Tepi, dasar - 13, Garis);
            p.Teks(Tepi, dasar, $"{struk.Nomor}  ·  {jejak}", 7.5, warna: Samar);
            p.Teks(Lebar - Tepi, dasar, $"Halaman {i + 1} dari {halaman.Count}", 7.5, warna: Samar, rata: Rata.Kanan);
        }

        return Dokumen(halaman, "Invoice " + struk.Nomor, dicetak);
    }

    // ---------- Bagian-bagian invoice ----------

    /// <returns>Posisi y di bawah kop.</returns>
    private static double Kop(Halaman h, Struk struk, IdentitasUsaha identitas)
    {
        const double atas = 30, logo = 60;
        var x = Tepi;
        if (Logo.Ada)
        {
            h.Gambar(Tepi, atas, logo, logo);
            x += logo + 14;
        }

        var lebarKiri = Lebar - Tepi - 190 - x;
        var y = atas + 19;
        h.Teks(x, y, struk.Toko, 16, tebal: true, warna: BiruTua);
        y += 14;
        h.Teks(x, y, struk.Ruang, 9, warna: Redup);
        var kontak = new List<string>();
        if (!string.IsNullOrWhiteSpace(identitas.Alamat)) kontak.AddRange(Bungkus(identitas.Alamat, 8.5, false, lebarKiri));
        var baris = string.Join("  ·  ", new[]
        {
            string.IsNullOrWhiteSpace(identitas.Telepon) ? null : "Telp. " + identitas.Telepon.Trim(),
            string.IsNullOrWhiteSpace(identitas.Npwp) ? null : "NPWP " + identitas.Npwp.Trim(),
        }.Where(s => s is not null));
        if (baris.Length > 0) kontak.Add(baris);
        foreach (var k in kontak)
        {
            y += 12;
            h.Teks(x, y, k, 8.5, warna: Redup);
        }

        var kanan = Lebar - Tepi;
        h.Teks(kanan, atas + 24, "INVOICE", 26, tebal: true, warna: Biru, rata: Rata.Kanan);
        h.Teks(kanan, atas + 40, struk.Nomor, 9.5, tebal: true, warna: Tinta, rata: Rata.Kanan);
        h.Teks(kanan, atas + 53, struk.Waktu, 9, warna: Redup, rata: Rata.Kanan);

        var bawah = Math.Max(atas + logo, y) + 16;
        h.Garis(Tepi, bawah, kanan, bawah, Biru, tebal: 1.2);
        return bawah + 16;
    }

    /// <summary>Kartu pembeli di kiri, rincian transaksi di kanan.</summary>
    private static double KartuPihak(Halaman h, double y, Struk struk)
    {
        const double jarak = 14;
        var lebar = (Isi - jarak) / 2;

        var nama = Bungkus(struk.Pelanggan ?? "Pembeli umum", 11, true, lebar - 28);
        var rincian = new List<(string, string)>
        {
            ("Ruang", struk.Ruang),
            ("Kasir", struk.Kasir ?? "-"),
            ("Pembayaran", struk.Pembayaran.Count > 0 ? struk.Pembayaran[0].Judul : "-"),
        };
        var tinggi = Math.Max(30 + nama.Count * 14 + (struk.Pelanggan is null ? 12 : 0), 30 + rincian.Count * 14) + 8;

        h.Kotak(Tepi, y, lebar, tinggi, Warna.Abu(0.965));
        h.Kotak(Tepi, y, 3, tinggi, Oranye);
        h.Teks(Tepi + 14, y + 18, struk.Pelanggan is null ? "PEMBELI" : "DITAGIHKAN KEPADA", 7.5, tebal: true, warna: Redup);
        for (var i = 0; i < nama.Count; i++) h.Teks(Tepi + 14, y + 34 + i * 14, nama[i], 11, tebal: true, warna: Tinta);
        if (struk.Pelanggan is null)
            h.Teks(Tepi + 14, y + 34 + nama.Count * 14, "Transaksi tunai di meja kasir", 8.5, warna: Redup);

        var x = Tepi + lebar + jarak;
        h.Kotak(x, y, lebar, tinggi, Warna.Abu(0.965));
        h.Kotak(x, y, 3, tinggi, Biru);
        h.Teks(x + 14, y + 18, "RINCIAN TRANSAKSI", 7.5, tebal: true, warna: Redup);
        for (var i = 0; i < rincian.Count; i++)
        {
            var (judul, nilai) = rincian[i];
            h.Teks(x + 14, y + 33 + i * 14, judul, 9, warna: Redup);
            h.Teks(x + lebar - 14, y + 33 + i * 14, Potong(nilai, 9, true, lebar - 110), 9, tebal: true, warna: Tinta,
                rata: Rata.Kanan);
        }
        return y + tinggi + 18;
    }

    private static double KepalaTabel(Halaman h, double y)
    {
        const double tinggi = 24;
        h.Kotak(Tepi, y, Isi, tinggi, BiruMuda);
        h.Garis(Tepi, y + tinggi, Lebar - Tepi, y + tinggi, Biru, tebal: 0.8);
        var dasar = y + 15.5;
        var x = Tepi;
        h.Teks(x + Sel, dasar, "NO", 7.5, tebal: true, warna: BiruTua);
        x += KolNo;
        h.Teks(x + Sel, dasar, "BARANG", 7.5, tebal: true, warna: BiruTua);
        x += KolBarang;
        h.Teks(x + KolJumlah - Sel, dasar, "JUMLAH", 7.5, tebal: true, warna: BiruTua, rata: Rata.Kanan);
        x += KolJumlah;
        h.Teks(x + KolHarga - Sel, dasar, "HARGA (RP)", 7.5, tebal: true, warna: BiruTua, rata: Rata.Kanan);
        x += KolHarga;
        h.Teks(x + KolSubtotal - Sel, dasar, "SUBTOTAL (RP)", 7.5, tebal: true, warna: BiruTua, rata: Rata.Kanan);
        return y + tinggi;
    }

    /// <summary>Cap status dan terbilang di kiri, angka-angka di kanan.</summary>
    /// <returns>Posisi y di bawah bagian ini.</returns>
    private static double Ringkasan(Halaman h, double y, Struk struk, IReadOnlyList<string> terbilang)
    {
        const double lebar = 236;
        var kiri = Lebar - Tepi - lebar;
        var kanan = Lebar - Tepi;
        var yKanan = y;

        foreach (var (judul, nilai) in struk.Rincian)
        {
            yKanan += 16;
            h.Teks(kiri + 10, yKanan, judul, 9.5, warna: Redup);
            h.Teks(kanan - 10, yKanan, nilai, 9.5, warna: Tinta, rata: Rata.Kanan);
        }
        yKanan += 12;
        h.Kotak(kiri, yKanan, lebar, 32, Biru);
        h.Teks(kiri + 10, yKanan + 20.5, "TOTAL", 10, tebal: true, warna: Warna.Putih);
        h.Teks(kanan - 10, yKanan + 21.5, struk.Total, 14, tebal: true, warna: Warna.Putih, rata: Rata.Kanan);
        yKanan += 32 + 4;
        foreach (var (judul, nilai) in struk.Pembayaran)
        {
            yKanan += 15;
            h.Teks(kiri + 10, yKanan, judul, 9, warna: Redup);
            h.Teks(kanan - 10, yKanan, nilai, 9, warna: Tinta, rata: Rata.Kanan);
        }

        var (cap, warnaCap) = struk.Status switch
        {
            StatusBayar.Lunas => ("LUNAS", Hijau),
            StatusBayar.Sebagian => ("DIBAYAR SEBAGIAN", Oranye),
            _ => ("BELUM LUNAS", Merah),
        };
        h.Stempel(Tepi + 4, y + 8, cap, warnaCap);

        var yKiri = y + 80;
        h.Teks(Tepi, yKiri, "TERBILANG", 7.5, tebal: true, warna: Redup);
        for (var i = 0; i < terbilang.Count; i++)
            h.Teks(Tepi, yKiri + 15 + i * 13, terbilang[i], 9.5, miring: true, warna: Tinta);
        yKiri += 15 + terbilang.Count * 13;

        return Math.Max(yKanan, yKiri);
    }

    /// <summary>Kolom tanda tangan dan cap, supaya invoice bisa jadi bukti serah terima.</summary>
    private static void TandaTangan(Halaman h, double x, double y, double lebar, Struk struk)
    {
        const double jarak = 16;
        var kolom = (lebar - jarak) / 2;
        var isi = new[]
        {
            ("Hormat kami,", struk.Kasir, "Kasir · cap toko"),
            ("Diterima oleh,", struk.Pelanggan, "Pembeli"),
        };
        for (var i = 0; i < isi.Length; i++)
        {
            var (judul, nama, peran) = isi[i];
            var kiri = x + i * (kolom + jarak);
            var tengah = kiri + kolom / 2;
            h.Teks(tengah, y + 12, judul, 9, warna: Redup, rata: Rata.Tengah);
            h.Garis(kiri, y + 74, kiri + kolom, y + 74, Warna.Abu(0.55), tebal: 0.6);
            h.Teks(tengah, y + 88, nama is null ? "(                              )" : Potong(nama, 9, true, kolom), 9,
                tebal: nama is not null, warna: Tinta, rata: Rata.Tengah);
            h.Teks(tengah, y + 100, peran, 7.5, warna: Samar, rata: Rata.Tengah);
        }
    }

    /// <summary>
    /// Kode QR berisi nomor nota. Dipindai dengan scanner di kolom cari Riwayat, nota aslinya langsung
    /// muncul, dan isinya bisa dicocokkan dengan kertas di tangan.
    /// </summary>
    private static void Verifikasi(Halaman h, double x, double y, double lebar, double tinggi, Struk struk)
    {
        const double qr = 62;
        h.Kotak(x, y, lebar, tinggi, BiruMuda);
        h.Kotak(x, y, 3, tinggi, Biru);
        h.Kotak(x + 12, y + (tinggi - qr) / 2 - 3, qr + 6, qr + 6, Warna.Putih);
        h.Qr(x + 15, y + (tinggi - qr) / 2, qr, struk.Nomor);

        var kiri = x + 12 + qr + 6 + 12;
        var ruang = x + lebar - 10 - kiri;
        h.Teks(kiri, y + 20, "Cek keaslian invoice", 9.5, tebal: true, warna: BiruTua);
        var keterangan = Bungkus(
            "Pindai QR atau ketik nomor nota di menu Riwayat GRANDEX. Invoice sah bila nomor, tanggal, barang, " +
            "dan totalnya sama dengan catatan sistem.",
            8, false, ruang);
        for (var i = 0; i < keterangan.Count; i++) h.Teks(kiri, y + 34 + i * 10.5, keterangan[i], 8, warna: Redup);
    }

    /// <summary>Potong teks satu baris dengan elipsis kalau tidak muat.</summary>
    private static string Potong(string teks, double ukuran, bool tebal, double lebar)
    {
        teks = WinAnsi.Rapikan(teks);
        if (Metrik.Ukur(teks, ukuran, tebal) <= lebar) return teks;
        while (teks.Length > 1 && Metrik.Ukur(teks + "…", ukuran, tebal) > lebar) teks = teks[..^1];
        return teks.TrimEnd() + "…";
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
        private const int Piksel = 240; // ±100 dpi di ukuran cetak 60 pt; cukup tajam, berkas tetap kecil.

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
    }

    private static byte[] Kompres(byte[] data)
    {
        using var hasil = new MemoryStream();
        using (var zlib = new ZLibStream(hasil, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(data, 0, data.Length);
        return hasil.ToArray();
    }

    // ---------- Halaman & berkas PDF ----------

    private enum Rata { Kiri, Kanan, Tengah }

    private readonly record struct Warna(double R, double G, double B)
    {
        public static readonly Warna Putih = Abu(1);
        public static Warna Abu(double n) => new(n, n, n);
        public string Isi => $"{Angka(R)} {Angka(G)} {Angka(B)} rg";
        public string Garis => $"{Angka(R)} {Angka(G)} {Angka(B)} RG";
    }

    /// <summary>Isi satu halaman sebagai operator PDF. Koordinat diukur dari kiri atas, seperti di layar.</summary>
    private sealed class Halaman
    {
        private readonly StringBuilder _isi = new();
        public string Isi => _isi.ToString();
        public bool PakaiLogo { get; private set; }

        public void Teks(double x, double dasar, string teks, double ukuran, bool tebal = false, bool miring = false,
            Warna? warna = null, Rata rata = Rata.Kiri)
        {
            teks = WinAnsi.Rapikan(teks);
            var lebar = Metrik.Ukur(teks, ukuran, tebal);
            x -= rata switch { Rata.Kanan => lebar, Rata.Tengah => lebar / 2, _ => 0 };
            var huruf = tebal ? "F2" : miring ? "F3" : "F1";
            _isi.Append(CultureInfo.InvariantCulture,
                $"BT {(warna ?? Tinta).Isi} /{huruf} {Angka(ukuran)} Tf {Angka(x)} {Angka(Tinggi - dasar)} Td ");
            _isi.Append('(').Append(WinAnsi.Literal(teks)).Append(") Tj ET\n");
        }

        public void Garis(double x1, double y1, double x2, double y2, Warna warna, double tebal = 0.5) =>
            _isi.Append(CultureInfo.InvariantCulture,
                $"{warna.Garis} {Angka(tebal)} w {Angka(x1)} {Angka(Tinggi - y1)} m {Angka(x2)} {Angka(Tinggi - y2)} l S\n");

        public void Kotak(double x, double y, double lebar, double tinggi, Warna warna) =>
            _isi.Append(CultureInfo.InvariantCulture,
                $"{warna.Isi} {Angka(x)} {Angka(Tinggi - y - tinggi)} {Angka(lebar)} {Angka(tinggi)} re f\n");

        public void Bingkai(double x, double y, double lebar, double tinggi, Warna warna, double tebal = 0.8) =>
            _isi.Append(CultureInfo.InvariantCulture,
                $"{warna.Garis} {Angka(tebal)} w {Angka(x)} {Angka(Tinggi - y - tinggi)} {Angka(lebar)} {Angka(tinggi)} re S\n");

        public void Gambar(double x, double y, double lebar, double tinggi)
        {
            PakaiLogo = true;
            _isi.Append(CultureInfo.InvariantCulture,
                $"q {Angka(lebar)} 0 0 {Angka(tinggi)} {Angka(x)} {Angka(Tinggi - y - tinggi)} cm /Logo Do Q\n");
        }

        /// <summary>Cap miring bergaris dua, seperti stempel karet. (x, y) adalah sudut kiri atasnya sebelum diputar.</summary>
        public void Stempel(double x, double y, string teks, Warna warna)
        {
            const double ukuran = 13, sudut = 8;
            teks = WinAnsi.Rapikan(teks);
            var lebar = Metrik.Ukur(teks, ukuran, true) + 26;
            const double tinggi = 30;
            var (sin, cos) = Math.SinCos(sudut * Math.PI / 180);
            // Titik putar di tengah cap; semua koordinat di dalamnya relatif terhadap titik itu.
            var cx = x + lebar / 2;
            var cy = Tinggi - (y + 14 + tinggi / 2);
            _isi.Append(CultureInfo.InvariantCulture,
                $"q {Angka(cos)} {Angka(sin)} {Angka(-sin)} {Angka(cos)} {Angka(cx)} {Angka(cy)} cm\n" +
                $"{warna.Garis} 1.6 w {Angka(-lebar / 2)} {Angka(-tinggi / 2)} {Angka(lebar)} {Angka(tinggi)} re S\n" +
                $"0.6 w {Angka(-lebar / 2 + 3)} {Angka(-tinggi / 2 + 3)} {Angka(lebar - 6)} {Angka(tinggi - 6)} re S\n" +
                $"BT {warna.Isi} /F2 {Angka(ukuran)} Tf {Angka(-(lebar - 26) / 2)} {Angka(-ukuran * 0.35)} Td " +
                $"({WinAnsi.Literal(teks)}) Tj ET Q\n");
        }

        /// <summary>Tulisan besar miring samar di tengah halaman, digambar paling dulu supaya ada di belakang isi.</summary>
        public void TandaAir(string teks)
        {
            const double ukuran = 96;
            teks = WinAnsi.Rapikan(teks);
            var lebar = Metrik.Ukur(teks, ukuran, true);
            var (sin, cos) = Math.SinCos(35 * Math.PI / 180);
            _isi.Append(CultureInfo.InvariantCulture,
                $"q {Angka(cos)} {Angka(sin)} {Angka(-sin)} {Angka(cos)} {Angka(Lebar / 2)} {Angka(Tinggi / 2)} cm " +
                $"BT {Warna.Abu(0.935).Isi} /F2 {Angka(ukuran)} Tf {Angka(-lebar / 2)} {Angka(-ukuran * 0.35)} Td " +
                $"({WinAnsi.Literal(teks)}) Tj ET Q\n");
        }

        /// <summary>Kode QR sebagai kotak-kotak vektor, jadi tetap tajam dicetak sebesar apa pun.</summary>
        public void Qr(double x, double y, double ukuran, string isi)
        {
            using var pembuat = new QRCodeGenerator();
            using var data = pembuat.CreateQrCode(isi, QRCodeGenerator.ECCLevel.M);
            var modul = data.ModuleMatrix;
            var sisi = ukuran / modul.Count;
            _isi.Append(Warna.Abu(0).Isi).Append('\n');
            for (var r = 0; r < modul.Count; r++)
                for (var c = 0; c < modul.Count; c++)
                {
                    if (!modul[r][c]) continue;
                    // Modul gelap yang berderet digabung jadi satu kotak, supaya PDF-nya ringkas.
                    var awal = c;
                    while (c + 1 < modul.Count && modul[r][c + 1]) c++;
                    _isi.Append(CultureInfo.InvariantCulture,
                        $"{Angka(x + awal * sisi)} {Angka(Tinggi - y - (r + 1) * sisi)} {Angka((c - awal + 1) * sisi)} {Angka(sisi)} re ");
                }
            _isi.Append("f\n");
        }
    }

    private static string Angka(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Satu objek PDF: kamus, dan isi stream kalau ada.</summary>
    private sealed record Objek(string Kamus, byte[]? Stream = null);

    private static byte[] Dokumen(IReadOnlyList<Halaman> halaman, string judul, DateTimeOffset dibuat)
    {
        // Nomor objek: 1 katalog, 2 daftar halaman, 3-5 huruf, 6 info, 7-8 logo, lalu sepasang halaman+isi per halaman.
        const int pertama = 9;
        var objek = new List<Objek>
        {
            new("<< /Type /Catalog /Pages 2 0 R >>"),
            new($"<< /Type /Pages /Count {halaman.Count} /Kids [{string.Join(" ", halaman.Select((_, i) => $"{pertama + 2 * i} 0 R"))}] >>"),
            new("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            new("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"),
            new("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Oblique /Encoding /WinAnsiEncoding >>"),
            new($"<< /Title ({WinAnsi.Literal(WinAnsi.Rapikan(judul))}) /Author (GRANDEX) /Creator (GRANDEX) " +
                $"/Producer (GRANDEX) /CreationDate (D:{dibuat.UtcDateTime:yyyyMMddHHmmss}Z) >>"),
        };
        if (Logo.Ada)
        {
            var (lebar, tinggi, rgb, alfa) = Logo.Isi;
            objek.Add(new($"<< /Type /XObject /Subtype /Image /Width {lebar} /Height {tinggi} /ColorSpace /DeviceRGB " +
                          $"/BitsPerComponent 8 /Filter /FlateDecode /SMask 8 0 R /Length {rgb.Length} >>", rgb));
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
            var logo = halaman[i].PakaiLogo ? " /XObject << /Logo 7 0 R >>" : "";
            objek.Add(new($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Angka(Lebar)} {Angka(Tinggi)}] " +
                          $"/Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >>{logo} >> /Contents {pertama + 1 + 2 * i} 0 R >>"));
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
        Tulis($"trailer\n<< /Size {objek.Count + 1} /Root 1 0 R /Info 6 0 R >>\nstartxref\n{xref}\n%%EOF\n");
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
