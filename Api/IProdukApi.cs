using GRANDEX.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GRANDEX.Api;

public interface IProdukApi
{
    /// <summary>Seluruh katalog POS beserta harga yang berlaku hari ini dan stok di satu ruang.</summary>
    Task<IReadOnlyList<Produk>> AmbilProdukAsync(long idRuang, CancellationToken ct = default);
}

public class ProdukApi(ErpHttp http, ILogger<ProdukApi>? log = null) : IProdukApi
{
    private readonly ILogger _log = log ?? NullLogger<ProdukApi>.Instance;

    /// <summary>Katalog sebelumnya, untuk mencatat barang yang mendadak hilang dari jawaban server.</summary>
    private (long IdRuang, HashSet<long> Id, int Berstok)? _terakhir;

    public async Task<IReadOnlyList<Produk>> AmbilProdukAsync(long idRuang, CancellationToken ct = default)
    {
        var data = await http.AmbilSemuaAsync<PosProduct>($"/api/v1/pos/product?id_ruang={idRuang}", ct);
        // Barang bisa tampil di dua halaman kalau katalog berubah di tengah pengambilan.
        List<Produk> katalog = [.. data.DistinctBy(p => p.Id).Select(KeProduk)];
        Catat(idRuang, katalog, data.Count - katalog.Count);
        return katalog;
    }

    /// <summary>Katalog diambil tiap menit, jadi yang dicatat hanya yang berubah atau janggal.</summary>
    private void Catat(long idRuang, List<Produk> katalog, int ganda)
    {
        var id = katalog.Select(p => p.Id).ToHashSet();
        var berstok = katalog.Count(p => p.Stok > 0);
        var lama = _terakhir is { } t && t.IdRuang == idRuang ? _terakhir : null;
        _terakhir = (idRuang, id, berstok);

        // Baris yang tampil dua kali berarti urutan halaman bergeser, dan barang lain mungkin terlewat
        // walaupun jumlah barisnya sama dengan total_item.
        if (ganda > 0)
            _log.LogWarning("Katalog ruang {Ruang}: {Ganda} baris ganda, tersisa {Jumlah} barang",
                idRuang, ganda, katalog.Count);

        List<long> hilang = lama is null ? [] : [.. lama.Value.Id.Where(i => !id.Contains(i)).OrderBy(i => i)];
        if (hilang.Count > 0)
            _log.LogWarning("Katalog ruang {Ruang}: {Hilang} barang hilang dibanding sebelumnya, id {Id}",
                idRuang, hilang.Count, string.Join(", ", hilang.Take(20)) + (hilang.Count > 20 ? ", …" : ""));

        if (lama is null || lama.Value.Id.Count != id.Count || lama.Value.Berstok != berstok)
            _log.LogInformation("Katalog ruang {Ruang}: {Jumlah} barang, {Berstok} ada stoknya",
                idRuang, katalog.Count, berstok);
    }

    private static Produk KeProduk(PosProduct p) => new(p.Id, p.KodeBarang, p.Nama, p.StokAkhir,
    [
        .. p.Satuan.Where(s => s is { IdHargaJual: not null, Harga: not null })
            .OrderBy(s => s.Faktor)
            .Select(s => new SatuanProduk(
                s.IdSatuan, s.NamaSatuan, s.Faktor, s.IdHargaJual!.Value, ErpHttp.Desimal(s.Harga!)))
    ]);
}
