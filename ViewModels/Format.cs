using System.Globalization;

namespace GRANDEX.ViewModels;

internal static class Format
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");

    public static string Angka(decimal n) => n.ToString("#,0.##", Id);
    public static string Rupiah(decimal n) => "Rp " + Angka(n);
}
