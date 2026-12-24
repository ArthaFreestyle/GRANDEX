using System.Net.Http;
using GRANDEX.Models;

namespace GRANDEX.Api;

/// <summary>Draft pelunasan BON. Posting dan pembatalan wewenang SUPERADMIN, jadi tidak ada di sini.</summary>
public interface IPenerimaanApi
{
    Task<Penerimaan> BuatDraftAsync(PenerimaanBaru penerimaan);

    /// <summary>Draft pelanggan ini yang belum disahkan; alokasinya belum mengurangi piutang.</summary>
    Task<IReadOnlyList<Penerimaan>> DraftAsync(long idPelanggan, CancellationToken ct);
}

public class PenerimaanApi(ErpHttp http) : IPenerimaanApi
{
    private const string Path = "/api/v1/penerimaan-pembayaran";

    public async Task<Penerimaan> BuatDraftAsync(PenerimaanBaru penerimaan) =>
        (await http.KirimAsync<Penerimaan>(HttpMethod.Post, Path, penerimaan)).Data;

    public async Task<IReadOnlyList<Penerimaan>> DraftAsync(long idPelanggan, CancellationToken ct) =>
        await http.AmbilSemuaAsync<Penerimaan>($"{Path}?status=DRAFT&id_pelanggan={idPelanggan}", ct);
}
