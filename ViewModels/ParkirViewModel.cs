using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GRANDEX.Services;

namespace GRANDEX.ViewModels;

public partial class NotaParkirViewModel(NotaParkir nota) : ObservableObject
{
    private const int NamaTampil = 3;

    public NotaParkir Nota => nota;

    /// <summary>Isi keranjang adalah cara kasir mengenali pembelinya, jadi nama barang yang ditonjolkan.</summary>
    public string Judul => string.Join(", ", nota.Baris.Take(NamaTampil).Select(b => b.Nama))
        + (nota.Baris.Count > NamaTampil ? $", +{nota.Baris.Count - NamaTampil} lainnya" : "");

    public string Keterangan => $"{Waktu.Label(nota.Waktu)} · {nota.Baris.Count} barang"
        + (nota.Kasir is { } kasir ? " · " + kasir : "");

    public string Total => Format.Rupiah(nota.Total);

    /// <summary>Sudah ditekan sekali; tekanan berikutnya benar-benar membuang.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BuangLabel))]
    private bool _yakinBuang;

    public string BuangLabel => YakinBuang ? "Yakin buang?" : "Buang";
}

/// <summary>Daftar nota yang ditahan di ruang ini. Tampil di atas layar kasir.</summary>
public partial class ParkirViewModel(ISimpananParkir simpanan, SesiKasir sesi) : ObservableObject
{
    [ObservableProperty]
    private bool _terbuka;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdaGalat))]
    private string? _galat;

    public bool AdaGalat => Galat is not null;

    public ObservableCollection<NotaParkirViewModel> Daftar { get; } = [];
    public bool AdaNota => Daftar.Count > 0;
    public bool TanpaNota => Daftar.Count == 0;
    public string JumlahLabel => $"Ditahan ({Daftar.Count})";

    /// <summary>Kasir memilih nota untuk dilanjutkan; <see cref="KasirViewModel"/> yang mengisi keranjangnya.</summary>
    public event Action<NotaParkir>? MintaLanjut;

    /// <summary>Stok dan harga berbeda per ruang, jadi nota ruang lain tidak ditampilkan.</summary>
    public void Muat()
    {
        Daftar.Clear();
        foreach (var nota in simpanan.Semua.Where(n => n.IdRuang == sesi.Ruang?.Id))
            Daftar.Add(new NotaParkirViewModel(nota));
        OnPropertyChanged(nameof(AdaNota));
        OnPropertyChanged(nameof(TanpaNota));
        OnPropertyChanged(nameof(JumlahLabel));
    }

    /// <inheritdoc cref="ISimpananParkir.Tambah"/>
    internal bool Tahan(NotaParkir nota)
    {
        var tersimpan = simpanan.Tambah(nota);
        Muat();
        return tersimpan;
    }

    internal void Keluarkan(NotaParkir nota)
    {
        simpanan.Hapus(nota.Id);
        Muat();
    }

    [RelayCommand]
    private void Buka()
    {
        Galat = null;
        Muat();
        Terbuka = true;
    }

    [RelayCommand]
    public void Tutup() => Terbuka = false;

    [RelayCommand]
    private void Lanjutkan(NotaParkirViewModel nota)
    {
        Galat = null;
        MintaLanjut?.Invoke(nota.Nota);
    }

    [RelayCommand]
    private void Buang(NotaParkirViewModel nota)
    {
        if (nota.YakinBuang)
        {
            Keluarkan(nota.Nota);
            return;
        }
        foreach (var n in Daftar) n.YakinBuang = n == nota;
    }
}
