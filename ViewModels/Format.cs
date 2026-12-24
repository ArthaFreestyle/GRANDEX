using System.Globalization;

namespace GRANDEX.ViewModels;

internal static class Format
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");

    public static string Angka(decimal n) => n.ToString("#,0.##", Id);
    public static string Rupiah(decimal n) => "Rp " + Angka(n);

    /// <summary>Angka yang diketik kasir, dengan atau tanpa titik ribuan; null kalau bukan angka.</summary>
    public static decimal? Baca(string teks)
    {
        var bersih = teks.Replace("Rp", "", StringComparison.OrdinalIgnoreCase).Replace(" ", "").Trim();
        if (bersih.Length == 0) return 0;
        return decimal.TryParse(bersih, NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, Id, out var n)
            ? n
            : null;
    }
}
