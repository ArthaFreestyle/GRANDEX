namespace GRANDEX.Models;

public record LoginRequest(string Username, string Password);
public record SwitchContextRequest(long IdUserRole);
public record RefreshRequest(string RefreshToken);

public record LoginResult(
    string Token,
    DateTimeOffset ExpiresAt,
    string? RefreshToken,
    User User,
    IReadOnlyList<Grant> Grants,
    KonteksAktif? Aktif);

public record User(long Id, string Username, string? NamaLengkap);
public record Grant(long IdUserRole, string Role, long? IdUnitKerja, string? NamaUnitKerja);
public record KonteksAktif(long IdUserRole, string Role, long? IdUnitKerja);
