using GRANDEX.Models;

namespace GRANDEX.Api;

public class RuangApi(ErpHttp http)
{
    public Task<List<Ruang>> AmbilAktifAsync() => http.AmbilSemuaAsync<Ruang>("/api/v1/ruang?is_aktif=true");
}
