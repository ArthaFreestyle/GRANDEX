using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace GRANDEX.Services;

public interface IPrinterStruk
{
    /// <summary>Nama semua printer yang terpasang di Windows.</summary>
    Task<IReadOnlyList<string>> DaftarAsync();

    /// <summary>Lebar area cetak menurut driver, dalam milimeter.</summary>
    Task<double> LebarCetakAsync(string printer);

    /// <summary>Selesai saat struk masuk antrean Windows, belum tentu sudah keluar dari printer.</summary>
    Task CetakAsync(string printer, UkuranKertas kertas, Struk struk);

    /// <summary>Seperti <see cref="CetakAsync"/>, untuk kuitansi pelunasan BON.</summary>
    Task CetakKuitansiAsync(string printer, UkuranKertas kertas, Kuitansi kuitansi);
}

/// <summary>Kegagalan mencetak. Message aman ditampilkan ke kasir.</summary>
public class PrinterException(string pesan, Exception? sebab = null) : Exception(pesan, sebab);

/// <summary>Mencetak lewat driver Windows, jadi printer apa pun yang terpasang bisa dipakai.</summary>
public class PrinterWindows(ILogger<PrinterWindows> log) : IPrinterStruk
{
    public Task<IReadOnlyList<string>> DaftarAsync() => JalankanAsync<IReadOnlyList<string>>(() =>
    {
        using var server = new LocalPrintServer();
        return [.. Antrean(server).Select(a => a.FullName).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)];
    });

    public Task<double> LebarCetakAsync(string printer) => JalankanAsync(() =>
    {
        using var server = new LocalPrintServer();
        return Buka(server, printer).Cetak.Width / 96 * 25.4;
    });

    public Task CetakAsync(string printer, UkuranKertas kertas, Struk struk) =>
        CetakAsync(printer, "Struk " + struk.Nomor, (halaman, cetak) => DokumenStruk.Buat(struk, kertas, halaman, cetak));

    public Task CetakKuitansiAsync(string printer, UkuranKertas kertas, Kuitansi kuitansi) =>
        CetakAsync(printer, "Kuitansi " + kuitansi.Nomor,
            (halaman, cetak) => DokumenStruk.BuatKuitansi(kuitansi, kertas, halaman, cetak));

    private Task CetakAsync(string printer, string judul, Func<Size, Rect, FlowDocument> susun) => JalankanAsync(() =>
    {
        using var server = new LocalPrintServer();
        var (dialog, halaman, cetak) = Buka(server, printer);
        dialog.PrintDocument(((IDocumentPaginatorSource)susun(halaman, cetak)).DocumentPaginator, judul);
        return true;
    });

    private static (PrintDialog Dialog, Size Halaman, Rect Cetak) Buka(LocalPrintServer server, string printer)
    {
        var antrean = Antrean(server).FirstOrDefault(a => a.FullName == printer)
                      ?? throw new PrinterException($"Printer {printer} tidak ditemukan. Pilih printer lain di Pengaturan.");
        var dialog = new PrintDialog { PrintQueue = antrean };
        var area = antrean.GetPrintCapabilities(dialog.PrintTicket).PageImageableArea;
        var halaman = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        return (dialog, halaman, area is null
            ? new Rect(halaman)
            : new Rect(area.OriginWidth, area.OriginHeight, area.ExtentWidth, area.ExtentHeight));
    }

    private static PrintQueueCollection Antrean(LocalPrintServer server) =>
        server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]);

    /// <summary>Driver printer bisa lambat, jadi dijalankan di thread STA sendiri supaya layar kasir tidak macet.</summary>
    private Task<T> JalankanAsync<T>(Func<T> aksi)
    {
        var hasil = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                hasil.SetResult(aksi());
            }
            catch (PrinterException e)
            {
                log.LogWarning("{Pesan}", e.Message);
                hasil.SetException(e);
            }
            catch (Exception e) // Driver pihak ketiga bisa melempar galat jenis apa pun.
            {
                log.LogError(e, "Driver printer gagal");
                hasil.SetException(new PrinterException("Printer tidak merespons. Periksa kabel, kertas, dan dayanya.", e));
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return hasil.Task;
    }
}
