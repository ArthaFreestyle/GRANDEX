using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using GRANDEX.Models;
using GRANDEX.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GRANDEX.Api;

/// <summary>Satu pintu ke backend: JSON snake_case, buka amplop, dan ubah kegagalan jadi ApiException.</summary>
public class ErpHttp(IHttpClientFactory factory, ILogger<ErpHttp>? log = null, StatusKoneksi? koneksi = null)
{
    private readonly ILogger _log = log ?? NullLogger<ErpHttp>.Instance;

    /// <summary>Klien yang menyertakan token sesi lewat AuthHandler.</summary>
    public const string Sesi = "erp";

    /// <summary>Klien polos untuk endpoint auth.</summary>
    public const string Auth = "erp-auth";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public async Task<Amplop<T>> KirimAsync<T>(
        HttpMethod metode, string path, object? body = null, string klien = Sesi, string? token = null,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(metode, path);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var mulai = DateTimeOffset.UtcNow;
        var lama = Stopwatch.StartNew();
        try
        {
            using var response = await factory.CreateClient(klien).SendAsync(request, ct);
            koneksi?.Dijawab(response.StatusCode);
            if (!response.IsSuccessStatusCode)
            {
                var pesan = await BacaGalatAsync(response, ct);
                _log.Log((int)response.StatusCode >= 500 ? LogLevel.Error : LogLevel.Warning,
                    "{Metode} {Path} dijawab {Status} setelah {Lama} ms: {Pesan}",
                    metode, UntukLog(path), (int)response.StatusCode, lama.ElapsedMilliseconds, pesan);
                throw new ApiException(pesan, response.StatusCode);
            }

            return await response.Content.ReadFromJsonAsync<Amplop<T>>(Json, ct)
                   ?? throw new JsonException("Jawaban kosong");
        }
        catch (Exception e) when (e is HttpRequestException ||
                                  (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            koneksi?.TidakDijawab(mulai);
            _log.LogError(e, "{Metode} {Path} tidak mendapat jawaban setelah {Lama} ms",
                metode, UntukLog(path), lama.ElapsedMilliseconds);
            throw new ApiException("Tidak bisa terhubung ke server. Periksa jaringan, lalu coba lagi.", sebab: e);
        }
        catch (JsonException e)
        {
            _log.LogError(e, "{Metode} {Path} dijawab dengan isi yang tidak dikenali", metode, UntukLog(path));
            throw new ApiException("Jawaban server tidak dikenali.", sebab: e);
        }
    }

    /// <summary>Kata yang dicari bisa berupa nama pelanggan, jadi tidak ikut dicatat.</summary>
    private static string UntukLog(string path) => Regex.Replace(path, "(?<=[?&]search=)[^&]*", "***");

    /// <summary>Ambil seluruh halaman dari sebuah endpoint daftar.</summary>
    /// <exception cref="ApiException">
    /// Juga kalau yang diterima kurang dari jumlah yang disebut server. Daftar yang terpotong tidak boleh dianggap
    /// lengkap: di kasir, barang yang tidak ikut terbaca akan tampak habis.
    /// </exception>
    public async Task<List<T>> AmbilSemuaAsync<T>(string path, CancellationToken ct = default)
    {
        var pemisah = path.Contains('?') ? '&' : '?';
        var hasil = new List<T>();
        var rincian = new List<(int Baris, long? TotalItem, long? TotalPage)>();
        long seharusnya = 0;
        for (var halaman = 1; ; halaman++)
        {
            var isi = await KirimAsync<List<T>>(HttpMethod.Get, $"{path}{pemisah}size=100&page={halaman}", ct: ct);
            hasil.AddRange(isi.Data);
            rincian.Add((isi.Data.Count, isi.Paging?.TotalItem, isi.Paging?.TotalPage));
            seharusnya = Math.Max(seharusnya, isi.Paging?.TotalItem ?? 0);
            if (isi.Paging is not null && halaman < isi.Paging.TotalPage) continue;

            // Dicatat juga kalau daftarnya tetap diterima: total yang berubah di tengah jalan patut dicurigai.
            if (hasil.Count < seharusnya || rincian.DistinctBy(r => r.TotalItem).Count() > 1)
                _log.LogWarning("Halaman {Path} tidak cocok, terbaca {Jumlah} dari {Seharusnya}: {Rincian}",
                    UntukLog(path), hasil.Count, seharusnya, string.Join("; ", rincian.Select((r, i) =>
                        $"hal {i + 1} = {r.Baris} baris, total_item {r.TotalItem}, total_page {r.TotalPage}")));
            return hasil.Count >= seharusnya
                ? hasil
                : throw new ApiException($"Daftar dari server tidak lengkap ({hasil.Count} dari {seharusnya}). Coba lagi.");
        }
    }

    public static string Desimal(decimal nilai) => nilai.ToString("0.######", CultureInfo.InvariantCulture);
    public static decimal Desimal(string nilai) => decimal.Parse(nilai, CultureInfo.InvariantCulture);

    private static async Task<string> BacaGalatAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var kode = (int)response.StatusCode;
        if (kode >= 500) return $"Server sedang bermasalah ({kode}). Coba lagi sebentar lagi.";
        try
        {
            var isi = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            var pesan = isi.GetProperty("errors").GetString();
            if (isi.TryGetProperty("validation_errors", out var rincian) && rincian.ValueKind == JsonValueKind.Object)
                pesan += ": " + string.Join("; ", rincian.EnumerateObject().Select(p => $"{p.Name} {p.Value}"));
            if (!string.IsNullOrWhiteSpace(pesan)) return pesan;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            // Bukan bentuk galat dari kontrak; pakai pesan umum di bawah.
        }
        return $"Server menolak permintaan ({kode}).";
    }
}
