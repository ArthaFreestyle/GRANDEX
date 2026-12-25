using System.Globalization;

namespace GRANDEX.Services;

/// <summary>Tanggal dokumen dan jam yang ditampilkan selalu WIB, apa pun zona waktu komputernya.</summary>
public static class Waktu
{
    private static readonly TimeSpan Wib = TimeSpan.FromHours(7);

    public static DateOnly HariIni => DateOnly.FromDateTime(KeWib(DateTimeOffset.UtcNow).DateTime);
    public static string Label(DateTimeOffset waktu) =>
        KeWib(waktu).ToString("d MMM yyyy '·' HH.mm", CultureInfo.GetCultureInfo("id-ID"));

    internal static DateTimeOffset KeWib(DateTimeOffset waktu) => waktu.ToOffset(Wib);
}
