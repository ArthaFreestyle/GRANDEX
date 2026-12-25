using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace GRANDEX.Services;

/// <summary>
/// Catatan untuk menelusuri masalah di toko: satu berkas per hari (WIB), yang lama dibuang sendiri.
/// Ditulis langsung, bukan lewat antrean, supaya baris terakhir sebelum aplikasi mati tidak hilang.
/// </summary>
/// <remarks>Jangan catat password, token, isi permintaan, atau nama pelanggan: berkasnya tidak dienkripsi.</remarks>
public sealed class LogBerkas(string folder) : ILoggerProvider
{
    public const int HariDisimpan = 30;

    public static string FolderBawaan => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GRANDEX", "log");

    private readonly object _kunci = new();
    private DateOnly? _hari;

    /// <summary>Jam yang dipakai; diganti di test.</summary>
    internal Func<DateTimeOffset> Jam { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>
    /// Lewat dari ini, berkas hari itu dipindah ke ".1.log" dan mulai lagi dari kosong, jadi galat yang berulang
    /// terus tidak memenuhi disk.
    /// </summary>
    internal long UkuranMaks { get; set; } = 10 * 1024 * 1024;

    public ILogger CreateLogger(string kategori) => new Pencatat(this, kategori[(kategori.LastIndexOf('.') + 1)..]);

    public void Dispose()
    {
    }

    private void Tulis(LogLevel tingkat, string kategori, string pesan, Exception? galat)
    {
        var waktu = Waktu.KeWib(Jam());
        var isi = new StringBuilder()
            .Append(waktu.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(" [").Append(Nama(tingkat)).Append("] ").Append(kategori).Append(": ")
            .AppendLine(pesan.ReplaceLineEndings(" "));
        if (galat is not null) isi.Append("    ").AppendLine(galat.ToString().ReplaceLineEndings("\r\n    "));

        lock (_kunci)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var hari = DateOnly.FromDateTime(waktu.DateTime);
                if (_hari != hari)
                {
                    _hari = hari;
                    BuangYangLama(hari);
                }

                var berkas = Path.Combine(folder, NamaBerkas(hari) + ".log");
                if (new FileInfo(berkas) is { Exists: true } info && info.Length >= UkuranMaks)
                    File.Move(berkas, Path.Combine(folder, NamaBerkas(hari) + ".1.log"), overwrite: true);
                File.AppendAllText(berkas, isi.ToString());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Catatan yang gagal ditulis tidak boleh mengganggu kasir.
            }
        }
    }

    private static string NamaBerkas(DateOnly hari) =>
        "grandex-" + hari.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void BuangYangLama(DateOnly hari)
    {
        // Tanggalnya di nama berkas, jadi urutan nama sama dengan urutan waktu.
        var batas = NamaBerkas(hari.AddDays(-HariDisimpan));
        foreach (var berkas in Directory.GetFiles(folder, "grandex-*.log"))
        {
            if (string.CompareOrdinal(Path.GetFileName(berkas), batas) >= 0) continue;
            try
            {
                File.Delete(berkas);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Sedang dibuka orang; dicoba lagi besok.
            }
        }
    }

    private static string Nama(LogLevel tingkat) => tingkat switch
    {
        LogLevel.Critical => "FATAL",
        LogLevel.Error => "GALAT",
        LogLevel.Warning => "AWAS",
        LogLevel.Information => "INFO",
        _ => "RINCI"
    };

    private sealed class Pencatat(LogBerkas berkas, string kategori) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel tingkat) => tingkat != LogLevel.None;

        public void Log<TState>(
            LogLevel tingkat, EventId id, TState state, Exception? galat, Func<TState, Exception?, string> susun)
        {
            if (IsEnabled(tingkat)) berkas.Tulis(tingkat, kategori, susun(state, galat), galat);
        }
    }
}

public static class PemasanganLog
{
    public static ILoggingBuilder PakaiLogBerkas(this ILoggingBuilder logging, LogBerkas berkas)
    {
        // Bawaan Host juga menulis ke Event Log Windows dan konsol; di sini cukup berkas.
        logging.ClearProviders();
        logging.AddProvider(berkas);
        // HttpClient mencatat setiap URL lengkap, termasuk nama pelanggan yang dicari. ErpHttp sudah mencatat galatnya.
        logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        logging.AddFilter("Microsoft", LogLevel.Warning);
        return logging;
    }
}
