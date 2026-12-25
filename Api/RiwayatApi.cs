using System.Net.Http;
using GRANDEX.Models;

namespace GRANDEX.Api;

/// <summary>Membaca nota yang sudah tersimpan. Pembatalan bukan wewenang kasir, jadi tidak ada di sini.</summary>
public class RiwayatApi(ErpHttp http)
{
    private const string Path = "/api/v1/penjualan";

    public Task<Amplop<List<NotaRiwayat>>> AmbilAsync(FilterRiwayat filter, int halaman, CancellationToken ct)
    {
        var query = $"{Path}?id_ruang={filter.IdRuang}&status={filter.Status}&size=50&page={halaman}";
        if (filter.Cari.Length > 0) query += "&search=" + Uri.EscapeDataString(filter.Cari);
        if (filter.JenisPembayaran is { } jenis) query += "&jenis_pembayaran=" + jenis;
        if (filter.StatusPembayaran is { } bayar) query += "&status_pembayaran=" + bayar;
        if (filter.Dari is { } dari) query += $"&tanggal_dari={dari:yyyy-MM-dd}";
        if (filter.Sampai is { } sampai) query += $"&tanggal_sampai={sampai:yyyy-MM-dd}";
        return http.KirimAsync<List<NotaRiwayat>>(HttpMethod.Get, query, ct: ct);
    }

    public async Task<NotaRiwayat> AmbilSatuAsync(long id, CancellationToken ct) =>
        (await http.KirimAsync<NotaRiwayat>(HttpMethod.Get, $"{Path}/{id}", ct: ct)).Data;
}
