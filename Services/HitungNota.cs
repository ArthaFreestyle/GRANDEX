namespace GRANDEX.Services;

/// <summary>Angka di kaki nota, persis seperti yang dikirim ke server: <c>total = subtotal - diskon_nota + ppn + pembulatan</c>.</summary>
public readonly record struct RingkasanNota(
    decimal Subtotal, decimal DiskonNota, decimal Ppn, decimal Pembulatan, decimal Total)
{
    /// <summary>Dasar pengenaan pajak: harga setelah semua potongan.</summary>
    public decimal Dpp => Subtotal - DiskonNota;
}

public static class HitungNota
{
    /// <param name="diskonNota">Yang diketik kasir; dipotong ke subtotal kalau keranjang menyusut di bawahnya.</param>
    /// <param name="tarifPpn">Dalam persen; null kalau PPN tidak dipungut.</param>
    public static RingkasanNota Hitung(decimal subtotal, decimal diskonNota, decimal? tarifPpn)
    {
        var diskon = Math.Clamp(diskonNota, 0, Math.Max(0, subtotal));
        var dpp = subtotal - diskon;
        // Diskon nota mengurangi DPP, jadi PPN dihitung dari harga setelah potongan.
        var ppn = tarifPpn is { } tarif ? Math.Round(dpp * tarif / 100, MidpointRounding.AwayFromZero) : 0;
        // Yang dibayar pembeli selalu rupiah utuh.
        var total = Math.Round(dpp + ppn, MidpointRounding.AwayFromZero);
        return new RingkasanNota(subtotal, diskon, ppn, total - dpp - ppn, total);
    }

    /// <summary>Uang pas, lalu pembulatan ke 50 ribu dan 100 ribu di atasnya.</summary>
    public static IReadOnlyList<decimal> UangCepat(decimal total) =>
    [
        .. new[] { total, BulatkanKeAtas(total, 50_000), BulatkanKeAtas(total, 100_000) }
            .Distinct()
            .Where(n => n > 0)
    ];

    private static decimal BulatkanKeAtas(decimal nilai, decimal kelipatan) =>
        Math.Ceiling(nilai / kelipatan) * kelipatan;
}

/// <summary>Posisi piutang seorang pelanggan terhadap plafon kreditnya.</summary>
/// <param name="Plafon">null berarti tanpa batas.</param>
/// <param name="Piutang">Jumlah sisa tagihan nota KREDIT yang masih terbuka.</param>
public readonly record struct PosisiKredit(decimal? Plafon, decimal Piutang)
{
    /// <summary>Ruang kredit yang tersisa; null kalau tanpa batas. Bisa negatif kalau plafon diturunkan.</summary>
    public decimal? Sisa => Plafon - Piutang;

    /// <summary>Sama dengan aturan server saat posting: piutang berjalan ditambah nota ini tidak boleh melampaui plafon.</summary>
    public bool Cukup(decimal total) => Plafon is not { } plafon || Piutang + total <= plafon;
}
