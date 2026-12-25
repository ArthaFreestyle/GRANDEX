using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace GRANDEX.Services;

/// <param name="Nama">Hanya untuk ditampilkan; barang dan harganya dibaca ulang dari katalog saat dilanjutkan.</param>
/// <param name="HargaManual">Harga yang diketik kasir; null berarti ikut daftar harga.</param>
public record BarisParkir(
    long IdProduct, string Nama, long IdSatuan, int Jumlah, decimal? HargaManual, decimal DiskonPersen);

/// <summary>Keranjang yang ditahan sementara kasir melayani pembeli lain.</summary>
/// <param name="Total">Total saat ditahan, untuk memberi tahu kalau harganya sudah berubah.</param>
/// <param name="IdDraft">Draft di server dari percobaan bayar yang ditolak, supaya dipakai lagi.</param>
public record NotaParkir(
    Guid Id, long IdRuang, DateTimeOffset Waktu, string? Kasir, decimal DiskonNota, decimal Total, long? IdDraft,
    IReadOnlyList<BarisParkir> Baris);

/// <summary>
/// Nota yang ditahan disimpan di komputer kasir, bukan sebagai DRAFT di server: draft penjualan tidak bisa
/// dihapus lewat API, jadi yang batal dibeli akan menumpuk. Draft juga tidak menahan stok.
/// </summary>
public interface ISimpananParkir
{
    /// <summary>Urut dari yang paling lama ditahan.</summary>
    IReadOnlyList<NotaParkir> Semua { get; }

    /// <returns>false kalau berkasnya gagal ditulis, jadi notanya hanya ada sampai aplikasi ditutup.</returns>
    bool Tambah(NotaParkir nota);

    void Hapus(Guid id);
}

public class SimpananParkirBerkas(string berkas, ILogger<SimpananParkirBerkas>? log = null) : ISimpananParkir
{
    public static string BerkasBawaan => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GRANDEX", "parkir.json");

    private List<NotaParkir> _semua = Baca(berkas, log);

    public IReadOnlyList<NotaParkir> Semua => _semua;

    public bool Tambah(NotaParkir nota)
    {
        _semua = [.. _semua, nota];
        return Tulis();
    }

    public void Hapus(Guid id)
    {
        _semua = [.. _semua.Where(n => n.Id != id)];
        // Kalau gagal ditulis, notanya muncul lagi setelah aplikasi dibuka ulang dan bisa dibuang saat itu.
        Tulis();
    }

    private bool Tulis()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(berkas)!);
            // Lewat berkas sementara, supaya listrik yang padam di tengah jalan tidak merusak nota lain.
            var sementara = berkas + ".tmp";
            File.WriteAllText(sementara, JsonSerializer.Serialize(_semua));
            File.Move(sementara, berkas, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log?.LogError(e, "Nota yang ditahan gagal ditulis ke {Berkas}", berkas);
            return false;
        }
    }

    private static List<NotaParkir> Baca(string berkas, ILogger? log)
    {
        try
        {
            return File.Exists(berkas)
                ? JsonSerializer.Deserialize<List<NotaParkir>>(File.ReadAllText(berkas)) ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            log?.LogError(e, "Nota yang ditahan di {Berkas} tidak terbaca, jadi dianggap kosong", berkas);
            return [];
        }
    }
}
