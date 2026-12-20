using GRANDEX.Models;

namespace GRANDEX.Api;

public interface IProdukApi
{
    /// <summary>Seluruh katalog POS beserta harga yang berlaku hari ini dan stok di satu ruang.</summary>
    Task<IReadOnlyList<Produk>> AmbilProdukAsync(long idRuang, CancellationToken ct = default);
}

public class ProdukApi(ErpHttp http) : IProdukApi
{
    public async Task<IReadOnlyList<Produk>> AmbilProdukAsync(long idRuang, CancellationToken ct = default)
    {
        var data = await http.AmbilSemuaAsync<PosProduct>($"/api/v1/pos/product?id_ruang={idRuang}", ct);
        // Barang bisa tampil di dua halaman kalau katalog berubah di tengah pengambilan.
        return [.. data.DistinctBy(p => p.Id).Select(KeProduk)];
    }

    private static Produk KeProduk(PosProduct p) => new(p.Id, p.KodeBarang, p.Nama, p.StokAkhir,
    [
        .. p.Satuan.Where(s => s is { IdHargaJual: not null, Harga: not null })
            .OrderBy(s => s.Faktor)
            .Select(s => new SatuanProduk(
                s.IdSatuan, s.NamaSatuan, s.Faktor, s.IdHargaJual!.Value, ErpHttp.Desimal(s.Harga!)))
    ]);
}
