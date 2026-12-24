using System.IO;
using System.Text.Json;

namespace GRANDEX.Services;

/// <param name="TarifPpn">Dalam persen, misalnya 11.</param>
/// <param name="Printer">Nama printer di Windows; null kalau belum dipilih.</param>
/// <param name="Alamat">Identitas penjual di kop invoice; server belum menyimpannya.</param>
public record PilihanKasir(
    bool PungutPpn = true, decimal TarifPpn = 11, string? Printer = null,
    UkuranKertas Kertas = UkuranKertas.Otomatis, string? Alamat = null, string? Telepon = null, string? Npwp = null)
{
    public IdentitasUsaha Identitas => new(Alamat, Telepon, Npwp);

    public static bool TarifSah(decimal tarif) => tarif is > 0 and <= 100 && decimal.Round(tarif, 2) == tarif;
}

/// <summary>Pengaturan yang melekat pada komputer kasir ini dan bertahan setelah aplikasi ditutup.</summary>
public class PengaturanKasir(string berkas)
{
    public static string BerkasBawaan => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GRANDEX", "pengaturan.json");

    public PilihanKasir Pilihan { get; private set; } = Baca(berkas);

    /// <returns>false kalau berkasnya gagal ditulis, jadi pilihan hanya berlaku sampai aplikasi ditutup.</returns>
    public bool Simpan(PilihanKasir pilihan)
    {
        Pilihan = pilihan;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(berkas)!);
            File.WriteAllText(berkas, JsonSerializer.Serialize(pilihan));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static PilihanKasir Baca(string berkas)
    {
        try
        {
            if (!File.Exists(berkas)) return new();
            var pilihan = JsonSerializer.Deserialize<PilihanKasir>(File.ReadAllText(berkas)) ?? new();
            return PilihanKasir.TarifSah(pilihan.TarifPpn) ? pilihan : pilihan with { TarifPpn = 11 };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(); // Berkas rusak: kembali ke bawaan, PPN dipungut.
        }
    }
}
