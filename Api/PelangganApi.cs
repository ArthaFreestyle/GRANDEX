using System.Net.Http;
using GRANDEX.Models;

namespace GRANDEX.Api;

public interface IPelangganApi
{
    /// <summary>Pelanggan aktif yang kode atau namanya memuat <paramref name="cari"/>.</summary>
    Task<IReadOnlyList<Pelanggan>> CariAsync(string cari, CancellationToken ct);

    /// <summary>Kasir boleh mendaftarkan pelanggan baru langsung dari meja.</summary>
    Task<Pelanggan> BuatAsync(string nama);

    /// <summary>Jumlah sisa tagihan seluruh nota KREDIT pelanggan yang masih terbuka.</summary>
    Task<decimal> PiutangAsync(long idPelanggan, CancellationToken ct);

    /// <summary>Nota KREDIT yang masih punya sisa, urut dari yang paling lama.</summary>
    Task<IReadOnlyList<PiutangPelanggan>> NotaTerbukaAsync(long idPelanggan, CancellationToken ct);
}

public class PelangganApi(ErpHttp http) : IPelangganApi
{
    private const string Path = "/api/v1/pelanggan";

    public async Task<IReadOnlyList<Pelanggan>> CariAsync(string cari, CancellationToken ct)
    {
        var query = $"{Path}?is_aktif=true&size=20";
        if (cari.Length > 0) query += "&search=" + Uri.EscapeDataString(cari);
        return (await http.KirimAsync<List<Pelanggan>>(HttpMethod.Get, query, ct: ct)).Data;
    }

    public async Task<Pelanggan> BuatAsync(string nama) =>
        (await http.KirimAsync<Pelanggan>(HttpMethod.Post, Path, new PelangganBaru(nama))).Data;

    public async Task<decimal> PiutangAsync(long idPelanggan, CancellationToken ct) =>
        (await NotaTerbukaAsync(idPelanggan, ct)).Sum(p => ErpHttp.Desimal(p.SisaPiutang));

    public async Task<IReadOnlyList<PiutangPelanggan>> NotaTerbukaAsync(long idPelanggan, CancellationToken ct) =>
        await http.AmbilSemuaAsync<PiutangPelanggan>($"{Path}/{idPelanggan}/piutang", ct);
}
