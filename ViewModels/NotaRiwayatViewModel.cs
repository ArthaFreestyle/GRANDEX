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

    /// <summary>Struk salinan dari nota tersimpan, untuk dicetak ulang atau dijadikan invoice PDF.</summary>
    /// <param name="ruang">Dipakai kalau server tidak menyebut nama ruang nota ini.</param>
    /// <remarks>
    /// Nama kasir dan uang yang diterima tidak tersimpan di server, jadi tidak ikut tercetak.
    /// QRIS juga tercatat sebagai tunai, jadi nota lunas cukup ditulis "Dibayar".
    /// </remarks>
    public Struk KeStruk(string toko, string ruang)
    {
        var bon = nota.JenisPembayaran == "KREDIT";
        List<(string, string)> rincian = [("Subtotal", Subtotal)];
        if (AdaDiskon) rincian.Add(("Diskon nota", Diskon));
        if (ErpHttp.Desimal(nota.Ppn) != 0) rincian.Add(("PPN", Ppn));
        if (AdaPembulatan) rincian.Add(("Pembulatan", Pembulatan));

        return new Struk(
            toko, nota.NamaRuang ?? ruang, nota.Nomor, WaktuLabel, null, bon ? nota.NamaPelanggan : null,
            [
                .. (nota.Detail ?? []).Select(b => new BarisStruk(
                    ErpHttp.Desimal(b.DiskonBaris) is var diskon && diskon > 0
                        ? $"{b.NamaProduct} (diskon {Format.Rupiah(diskon)})"
                        : b.NamaProduct,
                    $"{Format.Angka(ErpHttp.Desimal(b.QtyInput))} {b.NamaSatuan}",
                    Format.Angka(ErpHttp.Desimal(b.HargaSatuanInput)), Format.Angka(ErpHttp.Desimal(b.Subtotal))))
            ],
            rincian, Total,
            bon ? [("BON", Total), ("Status", StatusBon)] : [("Dibayar", Total)],
            ErpHttp.Desimal(nota.Total),
            !bon ? StatusBayar.Lunas : nota.StatusPembayaran switch
            {
                "LUNAS" => StatusBayar.Lunas,
                "SEBAGIAN" => StatusBayar.Sebagian,
                _ => StatusBayar.Belum,
            },
            Salinan: true);
    }

    private string StatusBon => nota.StatusPembayaran switch
    {
        "LUNAS" => "Lunas",
        "SEBAGIAN" => "Dibayar sebagian",
        _ => "Belum dibayar",
    };

    private static string Uang(string nilai) => Format.Rupiah(ErpHttp.Desimal(nilai));
}
