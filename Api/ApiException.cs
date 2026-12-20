using System.Net;

namespace GRANDEX.Api;

/// <summary>Kegagalan panggilan backend. Message aman ditampilkan ke kasir.</summary>
public class ApiException(string pesan, HttpStatusCode? status = null, Exception? sebab = null)
    : Exception(pesan, sebab)
{
    /// <summary>null kalau jawaban server tidak pernah diterima dengan utuh.</summary>
    public HttpStatusCode? Status { get; } = status;

    /// <summary>true kalau permintaan mungkin saja sudah diproses server.</summary>
    public bool TidakPasti => Status is null || (int)Status >= 500;
}

/// <summary>Posting sudah dikirim, tetapi hasilnya belum bisa dipastikan.</summary>
public class StatusBelumPastiException(Exception sebab)
    : ApiException("Koneksi terputus saat menyimpan, jadi status nota belum pasti. " +
                   "Jangan buat transaksi ulang. Tekan “Coba lagi” untuk memastikan.", sebab: sebab);
