using GRANDEX.Services;
using Microsoft.Extensions.DependencyInjection;

namespace GRANDEX.Api;

public static class LayananErp
{
    public static IServiceCollection AddGrandErp(this IServiceCollection services, string baseUrl)
    {
        void Atur(System.Net.Http.HttpClient klien)
        {
            klien.BaseAddress = new Uri(baseUrl);
            klien.Timeout = TimeSpan.FromSeconds(20);
        }

        services.AddTransient<AuthHandler>();
        services.AddHttpClient(ErpHttp.Auth, Atur);
        services.AddHttpClient(ErpHttp.Sesi, Atur).AddHttpMessageHandler<AuthHandler>();

        services.AddSingleton<StatusKoneksi>();
        services.AddSingleton<ErpHttp>();
        services.AddSingleton<AuthApi>();
        services.AddSingleton<SesiKasir>();
        services.AddSingleton<RuangApi>();
        services.AddSingleton<RiwayatApi>();
        services.AddSingleton<IProdukApi, ProdukApi>();
        services.AddSingleton<IPenjualanApi, PenjualanApi>();
        services.AddSingleton<IPelangganApi, PelangganApi>();
        services.AddSingleton<IPenerimaanApi, PenerimaanApi>();
        return services;
    }
}
