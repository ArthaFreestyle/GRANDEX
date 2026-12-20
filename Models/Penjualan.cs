namespace GRANDEX.Models;

// Uang dan jumlah dikirim sebagai string desimal, sesuai kontrak.

public record PenjualanRequest(
    string Tanggal, long IdRuang, string JenisPembayaran, string Ppn, string Pembulatan,
    IReadOnlyList<PenjualanDetailInput> Detail);

public record PenjualanPatch(
    string Tanggal, long IdRuang, string JenisPembayaran, string Ppn, string Pembulatan);

public record PenjualanDetailRequest(IReadOnlyList<PenjualanDetailInput> Detail);

public record PenjualanDetailInput(
    long IdProduct, long IdSatuanInput, string QtyInput, long IdHargaJual, string HargaSatuanInput);

public record Penjualan(long Id, string Nomor, string Total, string Status)
{
    public const string Posted = "POSTED";
}
