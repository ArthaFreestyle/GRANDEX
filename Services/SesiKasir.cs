using System.Net;
using GRANDEX.Api;
using GRANDEX.Models;

namespace GRANDEX.Services;

/// <summary>Sesi login yang sedang berjalan. Hanya di memori: menutup aplikasi berarti harus masuk lagi.</summary>
public class SesiKasir(AuthApi auth)
{
    private static readonly TimeSpan Cadangan = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _kunci = new(1, 1);
    private LoginResult? _login;
    private string? _refreshToken;
    private long? _idUserRole;

    public User? User => _login?.User;
    public Ruang? Ruang { get; set; }

    /// <summary>Token tidak bisa diperbarui lagi. Bisa dipanggil dari luar thread UI.</summary>
    public event Action? Berakhir;

    public async Task<LoginResult> MasukAsync(string username, string password)
    {
        var hasil = await auth.LoginAsync(username, password);
        _refreshToken = hasil.RefreshToken;
        _idUserRole = hasil.Aktif?.IdUserRole;
        return _login = hasil;
    }

    public async Task PilihKonteksAsync(long idUserRole)
    {
        var token = _login?.Token ?? throw SesiHabis();
        _login = await auth.GantiKonteksAsync(token, idUserRole);
        _idUserRole = idUserRole;
    }

    public async Task KeluarAsync()
    {
        var refresh = _refreshToken;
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
        return login.ExpiresAt - DateTimeOffset.UtcNow > Cadangan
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

            // Token hasil refresh bisa terbit tanpa konteks kalau akun punya beberapa wewenang.
            if (hasil.Aktif is null && _idUserRole is { } grant)
                _login = await auth.GantiKonteksAsync(hasil.Token, grant).ConfigureAwait(false);
            return _login.Token;
        }
        catch (ApiException e) when (e.Status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized
                                         or HttpStatusCode.Forbidden)
        {
            Hapus();
            Berakhir?.Invoke();
            throw SesiHabis();
        }
        finally
        {
            _kunci.Release();
        }
    }

    private void Hapus()
    {
        _login = null;
        _refreshToken = null;
        _idUserRole = null;
    }

    private static ApiException SesiHabis() =>
        new("Sesi habis. Masuk lagi untuk melanjutkan.", HttpStatusCode.Unauthorized);
}
