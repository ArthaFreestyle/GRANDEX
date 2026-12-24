namespace GRANDEX.Models;

/// <summary>Pelanggan terdaftar; dipakai untuk nota BON (KREDIT) yang dibayar belakangan.</summary>
/// <param name="PlafonKredit">Batas piutang dalam rupiah; null berarti tanpa batas, bukan nol.</param>
public record Pelanggan(
    long Id, string? Kode, string Nama, string? Telepon, string? Alamat, bool IsAktif, string? PlafonKredit = null);

/// <summary>Satu nota KREDIT yang masih punya sisa tagihan.</summary>
public record PiutangPelanggan(
    long IdPenjualan, string Nomor, string Total, string SisaPiutang, DateTimeOffset? Tanggal = null);

public record PelangganBaru(string Nama);
