namespace GRANDEX.Models;

/// <summary>Satuan jual. <paramref name="Faktor"/> = isi dalam satuan dasar.</summary>
public record SatuanProduk(long Id, string Nama, long Faktor, long IdHargaJual, decimal HargaJual);

/// <summary>
/// Barang di layar kasir. <paramref name="Stok"/> selalu dalam satuan dasar.
/// <paramref name="Satuan"/> hanya yang sudah punya harga, dari yang terkecil; bisa kosong.
/// </summary>
public record Produk(long Id, string Kode, string Nama, long Stok, IReadOnlyList<SatuanProduk> Satuan);

// ---------- GET /api/v1/pos/product ----------

public record PosProduct(
    long Id, string KodeBarang, string Nama, IReadOnlyList<PosProductSatuan> Satuan, long StokAkhir);

public record PosProductSatuan(
    long IdSatuan, string NamaSatuan, long Faktor, long? IdHargaJual, string? Harga);
