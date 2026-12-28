using GRANDEX.Services;

namespace GRANDEX.Tests;

public class HitungNotaTests
{
    [Fact]
    public void TanpaDiskon_PpnDariSubtotal()
    {
        var r = HitungNota.Hitung(95_000, 0, 11);

        Assert.Equal(0, r.DiskonNota);
        Assert.Equal(10_450, r.Ppn);
        Assert.Equal(105_450, r.Total);
        Assert.Equal(0, r.Pembulatan);
    }

    [Fact]
    public void DiskonNota_MengurangiDppSebelumPpn()
    {
        var r = HitungNota.Hitung(100_000, 10_000, 11);

        Assert.Equal(90_000, r.Dpp);
        Assert.Equal(9_900, r.Ppn);
        Assert.Equal(99_900, r.Total);
    }

    [Fact]
    public void DiskonMelebihiSubtotal_DipotongKeSubtotal()
    {
        var r = HitungNota.Hitung(20_000, 50_000, 11);

        Assert.Equal(20_000, r.DiskonNota);
        Assert.Equal(0, r.Ppn);
        Assert.Equal(0, r.Total);
    }

    [Fact]
    public void DiskonNegatif_DianggapNol()
    {
        Assert.Equal(0, HitungNota.Hitung(10_000, -5, null).DiskonNota);
    }

    [Fact]
    public void TanpaPpn_TotalSamaDenganDpp()
    {
        var r = HitungNota.Hitung(50_000, 2_500, null);

        Assert.Equal(0, r.Ppn);
        Assert.Equal(47_500, r.Total);
    }

    [Fact]
    public void PpnPecahan_DibulatkanSetengahKeAtas()
    {
        // 1.050 × 11% = 115,5 → 116
        Assert.Equal(116, HitungNota.Hitung(1_050, 0, 11).Ppn);
    }

    // Bukan InlineData: atribut hanya bisa memuat double, dan 1.050,4 tidak persis lagi setelah jadi decimal.
    public static TheoryData<decimal, decimal> HargaPecahan => new()
    {
        { 1_050.5m, 0.5m }, // total dibulatkan ke rupiah utuh
        { 1_050.4m, -0.4m },
    };

    [Theory]
    [MemberData(nameof(HargaPecahan))]
    public void PembulatanMenutupSelisihKeRupiahUtuh(decimal subtotal, decimal pembulatan)
    {
        var r = HitungNota.Hitung(subtotal, 0, null);

        Assert.Equal(pembulatan, r.Pembulatan);
        // Rumus yang divalidasi server.
        Assert.Equal(r.Total, r.Subtotal - r.DiskonNota + r.Ppn + r.Pembulatan);
        Assert.Equal(decimal.Truncate(r.Total), r.Total);
    }

    [Fact]
    public void UangCepat_UangPasLaluKelipatan()
    {
        Assert.Equal(new[] { 37_500m, 50_000m, 100_000m }, HitungNota.UangCepat(37_500));
        Assert.Equal(new[] { 50_000m, 100_000m }, HitungNota.UangCepat(50_000));
        Assert.Equal(new[] { 100_000m }, HitungNota.UangCepat(100_000));
        Assert.Empty(HitungNota.UangCepat(0));
    }
}

public class PosisiKreditTests
{
    [Fact]
    public void TanpaPlafon_SelaluCukup()
    {
        var k = new PosisiKredit(null, 999_999_999);

        Assert.True(k.Cukup(1_000_000));
        Assert.Null(k.Sisa);
    }

    [Fact]
    public void TepatDiPlafon_MasihBoleh()
    {
        var k = new PosisiKredit(1_000_000, 400_000);

        Assert.True(k.Cukup(600_000));
        Assert.False(k.Cukup(600_001));
        Assert.Equal(600_000, k.Sisa);
    }

    [Fact]
    public void PlafonNol_MenolakSemuaBon()
    {
        Assert.False(new PosisiKredit(0, 0).Cukup(1));
    }

    [Fact]
    public void PlafonDiturunkan_SisaBisaNegatif()
    {
        var k = new PosisiKredit(100_000, 150_000);

        Assert.Equal(-50_000, k.Sisa);
        Assert.False(k.Cukup(0.01m));
    }
}
