namespace GRANDEX.Services;

/// <summary>Menuliskan nominal rupiah dengan huruf, seperti di kuitansi: angka di kertas jadi sulit diubah diam-diam.</summary>
public static class Terbilang
{
    private static readonly string[] Dasar =
        ["", "satu", "dua", "tiga", "empat", "lima", "enam", "tujuh", "delapan", "sembilan", "sepuluh", "sebelas"];

    /// <summary>Misalnya 1.250.000 menjadi "Satu juta dua ratus lima puluh ribu rupiah". Pecahan sen diabaikan.</summary>
    public static string Rupiah(decimal nilai)
    {
        var n = (long)decimal.Truncate(Math.Abs(nilai));
        var kata = (nilai < 0 ? "minus " : "") + (n == 0 ? "nol" : Sebut(n)) + " rupiah";
        return char.ToUpperInvariant(kata[0]) + kata[1..];
    }

    private static string Sebut(long n) => n switch
    {
        < 12 => Dasar[n],
        < 20 => Sebut(n - 10) + " belas",
        < 100 => Sebut(n / 10) + " puluh" + Sisa(n % 10),
        < 200 => "seratus" + Sisa(n - 100),
        < 1_000 => Sebut(n / 100) + " ratus" + Sisa(n % 100),
        < 2_000 => "seribu" + Sisa(n - 1_000),
        < 1_000_000 => Sebut(n / 1_000) + " ribu" + Sisa(n % 1_000),
        < 1_000_000_000 => Sebut(n / 1_000_000) + " juta" + Sisa(n % 1_000_000),
        < 1_000_000_000_000 => Sebut(n / 1_000_000_000) + " miliar" + Sisa(n % 1_000_000_000),
        _ => Sebut(n / 1_000_000_000_000) + " triliun" + Sisa(n % 1_000_000_000_000),
    };

    private static string Sisa(long n) => n == 0 ? "" : " " + Sebut(n);
}
