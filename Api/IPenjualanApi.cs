using System.Net;
using System.Net.Http;
using GRANDEX.Models;

namespace GRANDEX.Api;

public interface IPenjualanApi
{
    /// <summary>Buat draft, atau timpa isi draft yang sudah ada. Draft belum menyentuh stok.</summary>
    Task<Penjualan> SimpanDraftAsync(long? idDraft, PenjualanRequest nota);

    /// <summary>Posting nota. Aman diulang untuk id yang sama.</summary>
    /// <exception cref="StatusBelumPastiException">Hasilnya belum diketahui; ulangi dengan id yang sama.</exception>
    Task<Penjualan> PostingAsync(long id);
}

public class PenjualanApi(ErpHttp http) : IPenjualanApi
{
    private const string Path = "/api/v1/penjualan";

    public async Task<Penjualan> SimpanDraftAsync(long? idDraft, PenjualanRequest nota)
    {
        if (idDraft is not { } id)
            return (await http.KirimAsync<Penjualan>(HttpMethod.Post, Path, nota)).Data;

        // Baris dulu, baru header: total dan ppn divalidasi terhadap subtotal yang tersimpan.
        await http.KirimAsync<Penjualan>(HttpMethod.Put, $"{Path}/{id}/detail", new PenjualanDetailRequest(nota.Detail));
        return (await http.KirimAsync<Penjualan>(HttpMethod.Patch, $"{Path}/{id}",
            new PenjualanPatch(nota.Tanggal, nota.IdRuang, nota.IdPelanggan, nota.JenisPembayaran, nota.DiskonNota,
                nota.Ppn, nota.Pembulatan))).Data;
    }

    public async Task<Penjualan> PostingAsync(long id)
    {
        try
        {
            return (await http.KirimAsync<Penjualan>(HttpMethod.Post, $"{Path}/{id}/posting")).Data;
        }
        catch (ApiException galat) when (galat.TidakPasti || galat.Status == HttpStatusCode.Conflict)
        {
            // Jawabannya bisa hilang setelah nota terposting, jadi tanyakan status sebenarnya.
            Penjualan nota;
            try
            {
                nota = (await http.KirimAsync<Penjualan>(HttpMethod.Get, $"{Path}/{id}")).Data;
            }
            catch (ApiException)
            {
                throw new StatusBelumPastiException(galat);
            }

            if (nota.Status == Penjualan.Posted) return nota;
            // Tanpa jawaban sama sekali, posting tadi mungkin masih diproses server.
            if (galat.Status is null) throw new StatusBelumPastiException(galat);
            throw;
        }
    }
}
