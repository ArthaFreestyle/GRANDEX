namespace GRANDEX.Models;

/// <summary>Pelanggan terdaftar; dipakai untuk nota BON (KREDIT) yang dibayar belakangan.</summary>
public record Pelanggan(long Id, string? Kode, string Nama, string? Telepon, string? Alamat, bool IsAktif);

public record PelangganBaru(string Nama);
