using System.Net.Http;
using GRANDEX.Models;

namespace GRANDEX.Api;

public class AuthApi(ErpHttp http)
{
    public Task<LoginResult> LoginAsync(string username, string password) =>
        KirimAsync<LoginResult>("login", new LoginRequest(username, password));

    public Task<LoginResult> GantiKonteksAsync(string token, long idUserRole) =>
        KirimAsync<LoginResult>("switch-context", new SwitchContextRequest(idUserRole), token);

    public Task<LoginResult> RefreshAsync(string refreshToken) =>
        KirimAsync<LoginResult>("refresh", new RefreshRequest(refreshToken));

    public Task LogoutAsync(string refreshToken) =>
        KirimAsync<object>("logout", new RefreshRequest(refreshToken));

    private async Task<T> KirimAsync<T>(string aksi, object body, string? token = null) =>
        (await http.KirimAsync<T>(HttpMethod.Post, "/api/v1/auth/" + aksi, body, ErpHttp.Auth, token)
            .ConfigureAwait(false)).Data;
}
