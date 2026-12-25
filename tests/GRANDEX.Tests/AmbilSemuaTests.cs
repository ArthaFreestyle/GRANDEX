using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using GRANDEX.Api;

namespace GRANDEX.Tests;

public class AmbilSemuaTests
{
    private static HttpResponseMessage Halaman(int jumlah, long totalItem, long totalPage) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            data = Enumerable.Range(1, jumlah),
            paging = new { page = 1, size = 100, total_item = totalItem, total_page = totalPage }
        }), Encoding.UTF8, "application/json")
    };

    [Fact]
    public async Task Lengkap_SemuaHalamanDigabung()
    {
        var server = new ServerPalsu { Jawab = (_, path) => Halaman(path.EndsWith("page=3") ? 38 : 100, 238, 3) };

        Assert.Equal(238, (await new ErpHttp(server).AmbilSemuaAsync<int>("/x")).Count);
        Assert.Equal(3, server.Diterima.Count);
    }

    [Fact]
    public async Task BerhentiSebelumSelesai_DitolakBukanDianggapLengkap()
    {
        // Halaman kedua tiba-tiba mengaku yang terakhir, padahal halaman pertama menyebut 238 baris.
        var server = new ServerPalsu
        {
            Jawab = (_, path) => path.EndsWith("page=2") ? Halaman(100, 200, 2) : Halaman(100, 238, 3)
        };

        var e = await Assert.ThrowsAsync<ApiException>(() => new ErpHttp(server).AmbilSemuaAsync<int>("/x"));

        Assert.Contains("200 dari 238", e.Message);
    }
}
