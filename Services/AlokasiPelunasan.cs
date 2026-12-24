namespace GRANDEX.Services;

/// <summary>Pembagian uang pelunasan BON ke nota-nota yang masih terbuka.</summary>
public static class AlokasiPelunasan
{
    /// <summary>
    /// Lunasi nota paling lama lebih dulu, seperti antrean tagihan. Sisa uang yang tidak terbagi
    /// mengendap sebagai titipan pelanggan.
    /// </summary>
    /// <param name="sisa">Sisa piutang tiap nota, urut dari yang paling lama.</param>
    public static IReadOnlyList<decimal> BagiUrut(decimal jumlah, IReadOnlyList<decimal> sisa)
    {
        var hasil = new decimal[sisa.Count];
        var uang = Math.Max(0, jumlah);
        for (var i = 0; i < sisa.Count && uang > 0; i++)
        {
            hasil[i] = Math.Min(uang, Math.Max(0, sisa[i]));
            uang -= hasil[i];
        }
        return hasil;
    }

    /// <summary>Aturan yang sama dengan server saat draft dibuat; null kalau boleh dikirim.</summary>
    public static string? Periksa(decimal jumlah, IReadOnlyList<(string Nomor, decimal Alokasi, decimal Sisa)> baris)
    {
        if (jumlah <= 0) return "Isi uang yang diterima.";
        if (decimal.Round(jumlah, 2) != jumlah) return "Uang diterima paling banyak dua angka di belakang koma.";
        foreach (var (nomor, alokasi, sisa) in baris)
        {
            if (alokasi < 0) return $"Alokasi {nomor} tidak boleh minus.";
            if (decimal.Round(alokasi, 2) != alokasi) return $"Alokasi {nomor} paling banyak dua angka di belakang koma.";
            if (alokasi > sisa) return $"Alokasi {nomor} melebihi sisa tagihannya.";
        }
        if (baris.Sum(b => b.Alokasi) > jumlah) return "Jumlah alokasi melebihi uang yang diterima.";
        return null;
    }
}
