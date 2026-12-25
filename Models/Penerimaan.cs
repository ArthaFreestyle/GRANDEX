namespace GRANDEX.Models;

/// <summary>
/// Draft penerimaan pembayaran BON. Kasir hanya menyiapkan; SUPERADMIN yang memposting,
/// dan baru saat itu piutang pelanggan berkurang.
/// </summary>
/// <param name="Metode">TUNAI, TRANSFER, atau GIRO.</param>
/// <param name="NoReferensi">Nomor transfer atau nomor kuitansi.</param>
public record PenerimaanBaru(
    long IdPelanggan, string Tanggal, string Metode, string? NoReferensi, string Jumlah, string? Keterangan,
    IReadOnlyList<AlokasiInput> Alokasi);

public record AlokasiInput(long IdPenjualan, string Jumlah);

/// <summary>Penerimaan pembayaran seperti yang disimpan server. Pada daftar, alokasinya tidak ikut.</summary>
public record Penerimaan(
    long Id, string Nomor, DateTimeOffset Tanggal, string Metode, string Jumlah, string JumlahDialokasikan,
    string SisaBelumDialokasikan, string Status, string? NamaPelanggan = null, string? NoReferensi = null,
    IReadOnlyList<AlokasiPenerimaan>? Alokasi = null, DateTimeOffset? CreatedAt = null, long? CreatedBy = null);

/// <summary>Bagian pembayaran yang ditujukan ke satu nota BON.</summary>
public record AlokasiPenerimaan(string NomorPenjualan, string Jumlah);
