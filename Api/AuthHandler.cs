using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using GRANDEX.Services;

namespace GRANDEX.Api;

/// <summary>Menyertakan token sesi; kalau ditolak 401, token diperbarui lalu permintaan diulang sekali.</summary>
public class AuthHandler(SesiKasir sesi) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var token = await sesi.AmbilTokenAsync().ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await base.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Unauthorized) return response;

        response.Dispose();
        token = await sesi.PerbaruiTokenAsync(token).ConfigureAwait(false);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, ct).ConfigureAwait(false);
    }
}
