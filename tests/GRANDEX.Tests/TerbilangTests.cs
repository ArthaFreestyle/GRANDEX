using GRANDEX.Services;

namespace GRANDEX.Tests;

public class TerbilangTests
{
    [Theory]
    [InlineData(0, "Nol rupiah")]
    [InlineData(1, "Satu rupiah")]
    [InlineData(11, "Sebelas rupiah")]
    [InlineData(12, "Dua belas rupiah")]
    [InlineData(19, "Sembilan belas rupiah")]
    [InlineData(20, "Dua puluh rupiah")]
    [InlineData(100, "Seratus rupiah")]
    [InlineData(115, "Seratus lima belas rupiah")]
    [InlineData(250, "Dua ratus lima puluh rupiah")]
    [InlineData(1_000, "Seribu rupiah")]
    [InlineData(1_500, "Seribu lima ratus rupiah")]
    [InlineData(11_000, "Sebelas ribu rupiah")]
    [InlineData(100_000, "Seratus ribu rupiah")]
    [InlineData(1_443_000, "Satu juta empat ratus empat puluh tiga ribu rupiah")]
    [InlineData(2_000_001, "Dua juta satu rupiah")]
    [InlineData(1_000_000_000, "Satu miliar rupiah")]
    [InlineData(3_000_000_000_000, "Tiga triliun rupiah")]
    public void Rupiah(long nilai, string harapan) => Assert.Equal(harapan, Terbilang.Rupiah(nilai));

    [Fact]
    public void SenDiabaikan() => Assert.Equal("Seribu rupiah", Terbilang.Rupiah(1_000.75m));
}
