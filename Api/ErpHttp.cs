using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using GRANDEX.Models;

namespace GRANDEX.Api;

/// <summary>Satu pintu ke backend: JSON snake_case, buka amplop, dan ubah kegagalan jadi ApiException.</summary>
public class ErpHttp(IHttpClientFactory factory)
{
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

        try
        {
            using var response = await factory.CreateClient(klien).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new ApiException(await BacaGalatAsync(response, ct), response.StatusCode);

            return await response.Content.ReadFromJsonAsync<Amplop<T>>(Json, ct)
                   ?? throw new JsonException("Jawaban kosong");
        }
        catch (Exception e) when (e is HttpRequestException ||
                                  (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new ApiException("Tidak bisa terhubung ke server. Periksa jaringan, lalu coba lagi.", sebab: e);
        }
        catch (JsonException e)
        {
            throw new ApiException("Jawaban server tidak dikenali.", sebab: e);
        }
    }

    /// <summary>Ambil seluruh halaman dari sebuah endpoint daftar.</summary>
    /// <exception cref="ApiException">
    /// Juga kalau yang diterima kurang dari jumlah yang disebut server. Daftar yang terpotong tidak boleh dianggap
    /// lengkap: di kasir, barang yang tidak ikut terbaca akan tampak habis.
    /// </exception>
    public async Task<List<T>> AmbilSemuaAsync<T>(string path, CancellationToken ct = default)
    {
        var pemisah = path.Contains('?') ? '&' : '?';
        var hasil = new List<T>();
        long seharusnya = 0;
        for (var halaman = 1; ; halaman++)
        {
            var isi = await KirimAsync<List<T>>(HttpMethod.Get, $"{path}{pemisah}size=100&page={halaman}", ct: ct);
            hasil.AddRange(isi.Data);
            seharusnya = Math.Max(seharusnya, isi.Paging?.TotalItem ?? 0);
            if (isi.Paging is not null && halaman < isi.Paging.TotalPage) continue;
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
