using System.Windows;
using GRANDEX.Api;
using GRANDEX.Services;
using GRANDEX.ViewModels;
using GRANDEX.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GRANDEX;

public partial class App : Application
{
    private readonly IHost _host;

    public App()
    {
        // Paling awal, supaya gagal membaca setelan pun tercatat.
        var berkasLog = new LogBerkas(LogBerkas.FolderBawaan);
        CatatGalatTakTertangani(berkasLog.CreateLogger(nameof(App)));

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            // appsettings.json dibaca dari folder aplikasi, bukan folder tempat aplikasi dijalankan.
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Logging.PakaiLogBerkas(berkasLog);

        builder.Services.AddSingleton<ISimpananSesi>(new SimpananSesiBerkas(SimpananSesiBerkas.BerkasBawaan));
        builder.Services.AddGrandErp(builder.Configuration["Api:BaseUrl"]
            ?? throw new InvalidOperationException("Api:BaseUrl belum diisi di appsettings.json"));
        builder.Services.AddSingleton<MasukViewModel>();
        builder.Services.AddSingleton(new PengaturanKasir(PengaturanKasir.BerkasBawaan));
        builder.Services.AddSingleton<ISimpananParkir>(sp => new SimpananParkirBerkas(
            SimpananParkirBerkas.BerkasBawaan, sp.GetRequiredService<ILogger<SimpananParkirBerkas>>()));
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

    /// <summary>Hanya mencatat; aplikasi tetap berhenti seperti biasa.</summary>
    private static void CatatGalatTakTertangani(ILogger log)
    {
        // Galat di thread UI juga berakhir di sini.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            log.LogCritical(e.ExceptionObject as Exception, "Aplikasi berhenti karena galat yang tidak tertangani");
        TaskScheduler.UnobservedTaskException += (_, e) =>
            log.LogError(e.Exception, "Galat di pekerjaan latar yang tidak tertangani");
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _host.Start();
        _host.Services.GetRequiredService<ILogger<App>>().LogInformation(
            "Aplikasi dibuka, versi {Versi}, {Windows}", typeof(App).Assembly.GetName().Version, Environment.OSVersion);
        _host.Services.GetRequiredService<MainWindow>().Show();
        // Sesi dari kali terakhir aplikasi dibuka, kalau belum lewat masanya.
        _host.Services.GetRequiredService<MasukViewModel>().PulihkanCommand.Execute(null);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host.Services.GetRequiredService<ILogger<App>>().LogInformation("Aplikasi ditutup");
        _host.Dispose();
        base.OnExit(e);
    }
}
