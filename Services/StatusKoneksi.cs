using System.Net;
using System.Net.Http;
using GRANDEX.Api;
using Microsoft.Extensions.Logging;

namespace GRANDEX.Services;

/// <summary>
/// Apakah server sedang terjangkau. Diketahui dari permintaan biasa lewat <see cref="ErpHttp"/>, ditambah
/// pemeriksaan ringan ke /health supaya putus dan kembalinya koneksi ketahuan saat kasir tidak meminta apa-apa.
/// </summary>
public class StatusKoneksi(IHttpClientFactory factory, ILogger<StatusKoneksi>? log = null)
{
    /// <summary>Selama ada jawaban semuda ini, server tidak perlu ditanya lagi.</summary>
    private static readonly TimeSpan MasihSegar = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan BatasTunggu = TimeSpan.FromSeconds(5);

    private readonly object _kunci = new();
    private DateTimeOffset _jawabanTerakhir = DateTimeOffset.MinValue;
    private DateTimeOffset _sejak;
    private int _memeriksa;

    /// <summary>Jam yang dipakai; diganti di test.</summary>
    internal Func<DateTimeOffset> Jam { get; set; } = () => DateTimeOffset.UtcNow;

    public bool Putus { get; private set; }

    /// <summary>Bisa dipanggil dari luar thread UI.</summary>
    public event Action? Berubah;

    /// <summary>Server menjawab. Jawaban galat pun berarti terhubung, kecuali proxy yang bilang backend-nya mati.</summary>
    public void Dijawab(HttpStatusCode status)
    {
        if (status is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {
            Ubah(putus: true);
            return;
        }
        lock (_kunci) _jawabanTerakhir = Jam();
        Ubah(putus: false);
    }

    /// <param name="mulai">Kapan permintaannya dikirim. Diabaikan kalau sesudah itu server sudah menjawab yang lain.</param>
    public void TidakDijawab(DateTimeOffset mulai)
    {
        lock (_kunci)
            if (_jawabanTerakhir > mulai) return;
        Ubah(putus: true);
    }

    /// <summary>
    /// Tanyakan /health kalau sedang putus atau sudah lama tidak ada jawaban. Tidak lewat ErpHttp, supaya
    /// percobaan yang berulang selama putus tidak memenuhi log.
    /// </summary>
    public async Task PeriksaAsync()
    {
        lock (_kunci)
            if (!Putus && Jam() - _jawabanTerakhir < MasihSegar) return;
        if (Interlocked.Exchange(ref _memeriksa, 1) == 1) return;

        var mulai = Jam();
        try
        {
            using var batas = new CancellationTokenSource(BatasTunggu);
            using var jawaban = await factory.CreateClient(ErpHttp.Auth)
                .GetAsync("/health", HttpCompletionOption.ResponseHeadersRead, batas.Token);
            Dijawab(jawaban.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            TidakDijawab(mulai);
        }
        finally
        {
            Volatile.Write(ref _memeriksa, 0);
        }
    }

    private void Ubah(bool putus)
    {
        lock (_kunci)
        {
            if (Putus == putus) return;
            Putus = putus;
            if (putus)
            {
                _sejak = Jam();
                log?.LogWarning("Koneksi ke server putus");
            }
            else log?.LogInformation("Koneksi ke server kembali setelah {Detik:0} detik", (Jam() - _sejak).TotalSeconds);
        }
        Berubah?.Invoke();
    }
}
