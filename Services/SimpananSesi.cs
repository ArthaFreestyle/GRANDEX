using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GRANDEX.Models;

namespace GRANDEX.Services;

/// <summary>Yang cukup untuk melanjutkan sesi setelah aplikasi dibuka lagi. Password tidak pernah ikut.</summary>
/// <param name="RefreshToken">Sekali pakai; diganti setiap kali ditukar.</param>
/// <param name="IdUserRole">Wewenang kasir yang dipilih; null kalau server langsung menetapkannya.</param>
/// <param name="BerlakuSampai">Dihitung dari saat kredensial terakhir diketik, tidak bergeser saat token diperbarui.</param>
public record SesiTersimpan(
    string RefreshToken, long? IdUserRole, User User, Ruang? Ruang, DateTimeOffset BerlakuSampai);

public interface ISimpananSesi
{
    SesiTersimpan? Baca();
    void Simpan(SesiTersimpan sesi);
    void Hapus();
}

/// <summary>
/// Berkas sesi yang dienkripsi DPAPI: hanya akun Windows yang sama di komputer ini yang bisa membukanya,
/// jadi berkas yang tersalin ke komputer lain tidak berguna.
/// </summary>
public class SimpananSesiBerkas(string berkas) : ISimpananSesi
{
    public static string BerkasBawaan => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GRANDEX", "sesi.dat");

    // Mengikat berkas ke aplikasi ini; aplikasi lain dengan akun Windows yang sama tidak bisa membukanya begitu saja.
    private static readonly byte[] Garam = Encoding.UTF8.GetBytes("GRANDEX.SesiKasir.v1");

    public SesiTersimpan? Baca()
    {
        try
        {
            if (!File.Exists(berkas)) return null;
            var isi = ProtectedData.Unprotect(File.ReadAllBytes(berkas), Garam, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<SesiTersimpan>(isi);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException
                                      or JsonException)
        {
            Hapus(); // Rusak atau milik akun Windows lain: anggap tidak ada.
            return null;
        }
    }

    public void Simpan(SesiTersimpan sesi)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(berkas)!);
            var isi = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(sesi), Garam,
                DataProtectionScope.CurrentUser);
            // Tulis ke berkas sementara dulu, supaya aplikasi yang mati di tengah jalan tidak meninggalkan berkas setengah jadi.
            var sementara = berkas + ".tmp";
            File.WriteAllBytes(sementara, isi);
            File.Move(sementara, berkas, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            // Gagal menyimpan hanya berarti kasir harus masuk lagi saat aplikasi dibuka berikutnya.
        }
    }

    public void Hapus()
    {
        try
        {
            File.Delete(berkas);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Refresh token di dalamnya tetap kedaluwarsa sendiri, dan sudah dicabut kalau lewat Keluar.
        }
    }
}
