namespace GRANDEX.Models;

/// <summary>Nota di riwayat. <paramref name="Detail"/> hanya terisi saat satu nota dibuka.</summary>
public record NotaRiwayat(
    long Id, string Nomor, string Subtotal, string DiskonNota, string Ppn, string Pembulatan, string Total,
    string JenisPembayaran, string Status, DateTimeOffset CreatedAt, DateTimeOffset? PostedAt,
    string? AlasanBatal, IReadOnlyList<BarisRiwayat>? Detail,
    string? NamaPelanggan = null, string? StatusPembayaran = null, string? NamaRuang = null);

public record BarisRiwayat(
    string NamaProduct, string QtyInput, string NamaSatuan, string HargaSatuanInput, string Subtotal,
    string DiskonBaris = "0");

/// <summary>Null di mana pun berarti tidak dibatasi.</summary>
/// <param name="JenisPembayaran">TUNAI (termasuk QRIS) atau KREDIT (BON).</param>
/// <param name="StatusPembayaran">BELUM, SEBAGIAN, atau LUNAS.</param>
public record FilterRiwayat(
    long IdRuang, string Status, string Cari, DateOnly? Dari, DateOnly? Sampai,
    string? JenisPembayaran = null, string? StatusPembayaran = null);
