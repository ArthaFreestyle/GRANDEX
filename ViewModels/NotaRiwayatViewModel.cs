using CommunityToolkit.Mvvm.ComponentModel;
using GRANDEX.Api;
using GRANDEX.Models;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

public record BarisNota(string Nama, string Rincian, string Subtotal);

public partial class NotaRiwayatViewModel(NotaRiwayat nota) : ObservableObject
{
    [ObservableProperty]
    private bool _terpilih;

    public long Id => nota.Id;
    public string Nomor => nota.Nomor;
    public string WaktuLabel => Waktu.Label(nota.PostedAt ?? nota.CreatedAt);
    public string Keterangan => nota.JenisPembayaran == "KREDIT"
        ? $"{WaktuLabel} · BON {nota.NamaPelanggan}".TrimEnd() + nota.StatusPembayaran switch
        {
            "LUNAS" => " · lunas",
            "SEBAGIAN" => " · dibayar sebagian",
            "BELUM" => " · belum dibayar",
            _ => "",
        }
        : $"{WaktuLabel} · Tunai";
    public bool Dibatalkan => nota.Status == "BATAL";
    public string AlasanBatal => string.IsNullOrWhiteSpace(nota.AlasanBatal)
        ? "Nota ini dibatalkan."
        : "Dibatalkan: " + nota.AlasanBatal;

    public string Subtotal => Uang(nota.Subtotal);
    public string Diskon => "−" + Uang(nota.DiskonNota);
    public string Ppn => Uang(nota.Ppn);
    public string Pembulatan => Uang(nota.Pembulatan);
    public string Total => Uang(nota.Total);
    public bool AdaDiskon => ErpHttp.Desimal(nota.DiskonNota) != 0;
    public bool AdaPembulatan => ErpHttp.Desimal(nota.Pembulatan) != 0;

    public IReadOnlyList<BarisNota> Baris { get; } =
    [
        .. (nota.Detail ?? []).Select(b => new BarisNota(
            b.NamaProduct,
            $"{Format.Angka(ErpHttp.Desimal(b.QtyInput))} {b.NamaSatuan} × {Uang(b.HargaSatuanInput)}",
            Uang(b.Subtotal)))
    ];

    private static string Uang(string nilai) => Format.Rupiah(ErpHttp.Desimal(nilai));
}
