using System.Windows;
using GRANDEX.Api;
using GRANDEX.Services;
using GRANDEX.ViewModels;
using GRANDEX.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GRANDEX;

public partial class App : Application
{
    private readonly IHost _host;

    public App()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            // appsettings.json dibaca dari folder aplikasi, bukan folder tempat aplikasi dijalankan.
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Services.AddSingleton<ISimpananSesi>(new SimpananSesiBerkas(SimpananSesiBerkas.BerkasBawaan));
        builder.Services.AddGrandErp(builder.Configuration["Api:BaseUrl"]
            ?? throw new InvalidOperationException("Api:BaseUrl belum diisi di appsettings.json"));
        builder.Services.AddSingleton<MasukViewModel>();
        builder.Services.AddSingleton(new PengaturanKasir(PengaturanKasir.BerkasBawaan));
        builder.Services.AddSingleton<ISimpananParkir>(new SimpananParkirBerkas(SimpananParkirBerkas.BerkasBawaan));
        builder.Services.AddSingleton<IPrinterStruk, PrinterWindows>();
        builder.Services.AddSingleton<IInvoicePdf, InvoicePdfWindows>();
        builder.Services.AddSingleton<PengaturanViewModel>();
        builder.Services.AddSingleton<RiwayatViewModel>();
        builder.Services.AddSingleton<PelunasanViewModel>();
        builder.Services.AddSingleton<ParkirViewModel>();
        builder.Services.AddSingleton<KasirViewModel>();
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainWindow>();

        _host = builder.Build();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host.Start();
        _host.Services.GetRequiredService<MainWindow>().Show();
        // Sesi dari kali terakhir aplikasi dibuka, kalau belum lewat masanya.
        _host.Services.GetRequiredService<MasukViewModel>().PulihkanCommand.Execute(null);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host.Dispose();
        base.OnExit(e);
    }
}
