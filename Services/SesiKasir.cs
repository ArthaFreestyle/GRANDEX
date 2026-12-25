using System.Net;
using GRANDEX.Api;
using GRANDEX.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GRANDEX.Services;

/// <summary>
/// Sesi login yang sedang berjalan. Disimpan terenkripsi supaya aplikasi yang ditutup lalu dibuka lagi
/// tidak meminta kredensial, tetapi paling lama <see cref="Masa"/> sejak kredensial terakhir diketik.
/// </summary>
public class SesiKasir(AuthApi auth, ISimpananSesi simpanan, ILogger<SesiKasir>? log = null) : IDisposable
{
    private readonly ILogger _log = log ?? NullLogger<SesiKasir>.Instance;

    /// <summary>Kira-kira satu hari kerja dengan dua shift; setelah itu kredensial harus diketik lagi.</summary>
    public static readonly TimeSpan Masa = TimeSpan.FromHours(18);

    private static readonly TimeSpan Cadangan = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _kunci = new(1, 1);
    private readonly object _kunciBatas = new();
    private LoginResult? _login;
    private string? _refreshToken;
    private long? _idUserRole;
    private Ruang? _ruang;
    private DateTimeOffset? _batas;
    private Timer? _timerBatas;

    /// <summary>Jam yang dipakai; diganti di test.</summary>
    internal Func<DateTimeOffset> Jam { get; set; } = () => DateTimeOffset.UtcNow;

    public User? User => _login?.User;

    public Ruang? Ruang
    {
        get => _ruang;
        set
        {
            _ruang = value;
            Simpan();
        }
    }

    /// <summary>Token tidak bisa diperbarui lagi, atau masa sesi habis. Bisa dipanggil dari luar thread UI.</summary>
    public event Action? Berakhir;

    public async Task<LoginResult> MasukAsync(string username, string password)
    {
        var hasil = await auth.LoginAsync(username, password);
        _refreshToken = hasil.RefreshToken;
        _idUserRole = hasil.Aktif?.IdUserRole;
        _ruang = null;
        _login = hasil;
        AturBatas(Jam() + Masa);
        Simpan();
        _log.LogInformation("User id {User} masuk", hasil.User.Id);
        return hasil;
    }

    /// <summary>
    /// Lanjutkan sesi yang tersimpan dari kali terakhir aplikasi dibuka.
    /// </summary>
    /// <returns>null kalau tidak ada sesi yang masih berlaku; kasir harus masuk lagi.</returns>
    /// <exception cref="ApiException">Server tidak terjangkau. Sesi tersimpan dibiarkan untuk dicoba lagi.</exception>
    public async Task<LoginResult?> PulihkanAsync()
    {
        if (simpanan.Baca() is not { } tersimpan) return null;
        if (tersimpan.BerlakuSampai <= Jam())
        {
            simpanan.Hapus();
            return null;
        }

        await _kunci.WaitAsync();
        try
        {
            var hasil = await auth.RefreshAsync(tersimpan.RefreshToken);
            _refreshToken = hasil.RefreshToken; // yang lama sudah hangus di server
            _idUserRole = tersimpan.IdUserRole ?? hasil.Aktif?.IdUserRole;
            _ruang = tersimpan.Ruang;
            _login = hasil;
            AturBatas(tersimpan.BerlakuSampai);
            Simpan();

            if (hasil.Aktif is null && _idUserRole is { } grant)
                _login = await auth.GantiKonteksAsync(hasil.Token, grant);
            _log.LogInformation("Sesi user id {User} dilanjutkan", _login.User.Id);
            return _login;
        }
        catch (ApiException e) when (Ditolak(e))
        {
            // Refresh token kedaluwarsa, dicabut, atau akunnya dinonaktifkan.
            _log.LogWarning("Sesi tersimpan ditolak server; kasir harus masuk lagi");
            Hapus();
            return null;
        }
        finally
        {
            _kunci.Release();
        }
    }

    public async Task PilihKonteksAsync(long idUserRole)
    {
        var token = _login?.Token ?? throw SesiHabis();
        _login = await auth.GantiKonteksAsync(token, idUserRole);
        _idUserRole = idUserRole;
        Simpan();
    }

    public async Task KeluarAsync()
    {
        var refresh = _refreshToken;
        if (_login is { } login) _log.LogInformation("User id {User} keluar", login.User.Id);
        Hapus();
        if (refresh is null) return;
        try
        {
            await auth.LogoutAsync(refresh);
        }
        catch (ApiException)
        {
            // Sesi di aplikasi sudah dihapus; refresh token di server akan kedaluwarsa sendiri.
        }
    }

    public Task<string> AmbilTokenAsync()
    {
        var login = _login ?? throw SesiHabis();
        if (_batas is { } batas && Jam() >= batas)
        {
            Akhiri();
            throw SesiHabis();
        }
        return login.ExpiresAt - Jam() > Cadangan
            ? Task.FromResult(login.Token)
            : PerbaruiTokenAsync(login.Token);
    }

    /// <param name="tokenLama">Token yang ditolak; kalau sudah diganti permintaan lain, yang baru langsung dipakai.</param>
    public async Task<string> PerbaruiTokenAsync(string tokenLama)
    {
        await _kunci.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_login is null || _refreshToken is null) throw SesiHabis();
            if (_login.Token != tokenLama) return _login.Token;

            var hasil = await auth.RefreshAsync(_refreshToken).ConfigureAwait(false);
            _refreshToken = hasil.RefreshToken; // sekali pakai: simpan sebelum langkah berikutnya
            _login = hasil;
            Simpan();

            // Token hasil refresh bisa terbit tanpa konteks kalau akun punya beberapa wewenang.
            if (hasil.Aktif is null && _idUserRole is { } grant)
                _login = await auth.GantiKonteksAsync(hasil.Token, grant).ConfigureAwait(false);
            return _login.Token;
        }
        catch (ApiException e) when (Ditolak(e))
        {
            _log.LogWarning("Sesi berakhir: token tidak bisa diperbarui");
            Hapus();
            Berakhir?.Invoke();
            throw SesiHabis();
        }
        finally
        {
            _kunci.Release();
        }
    }

    public void Dispose()
    {
        _timerBatas?.Dispose();
        _kunci.Dispose();
    }

    // ---------- Masa sesi ----------

    private void AturBatas(DateTimeOffset batas)
    {
        lock (_kunciBatas)
        {
            _batas = batas;
            _timerBatas?.Dispose();
            // Timer .NET dibatasi sekitar 49 hari; 18 jam jauh di bawahnya.
            var sisa = batas - Jam();
            _timerBatas = new Timer(_ => Akhiri(), null, sisa > TimeSpan.Zero ? sisa : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Masa sesi habis: kasir harus mengetik kredensial lagi. Refresh token dicabut di server.</summary>
    private void Akhiri()
    {
        var refresh = _refreshToken;
        if (_login is null) return;
        _log.LogInformation("Sesi berakhir: sudah {Jam} jam sejak masuk", Masa.TotalHours);
        Hapus();
        Berakhir?.Invoke();
        if (refresh is not null) _ = CabutAsync(refresh);
    }

    private async Task CabutAsync(string refresh)
    {
        try
        {
            await auth.LogoutAsync(refresh).ConfigureAwait(false);
        }
        catch (ApiException)
        {
            // Dibiarkan kedaluwarsa sendiri di server.
        }
    }

    // ---------- Simpanan ----------

    private void Simpan()
    {
        if (_login is null || _refreshToken is null || _batas is not { } batas) return;
        simpanan.Simpan(new SesiTersimpan(_refreshToken, _idUserRole, _login.User, _ruang, batas));
    }

    private void Hapus()
    {
        lock (_kunciBatas)
        {
            _timerBatas?.Dispose();
            _timerBatas = null;
            _batas = null;
        }
        _login = null;
        _refreshToken = null;
        _idUserRole = null;
        // Ruang sengaja dibiarkan: layar kasir di belakang masih membacanya sampai kasir masuk lagi.
        simpanan.Hapus();
    }

    private static bool Ditolak(ApiException e) =>
        e.Status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    private static ApiException SesiHabis() =>
        new("Sesi habis. Masuk lagi untuk melanjutkan.", HttpStatusCode.Unauthorized);
}
