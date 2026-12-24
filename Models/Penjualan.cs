namespace GRANDEX.Models;

// Uang dan jumlah dikirim sebagai string desimal, sesuai kontrak.

/// <param name="IdPelanggan">Wajib untuk KREDIT (BON); null untuk nota tunai di depan meja.</param>
/// <param name="DiskonNota">Potongan rupiah untuk seluruh nota, di luar diskon per baris.</param>
public record PenjualanRequest(
    string Tanggal, long IdRuang, long? IdPelanggan, string JenisPembayaran, string DiskonNota, string Ppn,
    string Pembulatan, IReadOnlyList<PenjualanDetailInput> Detail);

public record PenjualanPatch(
    string Tanggal, long IdRuang, long? IdPelanggan, string JenisPembayaran, string DiskonNota, string Ppn,
    string Pembulatan);

public record PenjualanDetailRequest(IReadOnlyList<PenjualanDetailInput> Detail);

public record PenjualanDetailInput(
    long IdProduct, long IdSatuanInput, string QtyInput, long? IdHargaJual, string HargaSatuanInput,
    string DiskonBaris);

public record Penjualan(long Id, string Nomor, string Total, string Status)
{
    public const string Posted = "POSTED";
}
