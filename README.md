# GRANDEX

Aplikasi kasir untuk Windows, dipakai karyawan toko untuk melayani pembeli. Barang, stok, dan nota disimpan di server GRAND-ERP; kontrak API-nya ada di [`openapi.yaml`](openapi.yaml).

Yang bisa dilakukan dari layar kasir:

- jual lewat sentuhan, scanner barcode, atau keyboard, dengan diskon per barang dan per nota;
- terima Tunai, QRIS, atau BON (piutang pelanggan), dan catat pelunasannya;
- tahan nota untuk melayani pembeli lain, lalu lanjutkan;
- cetak struk 58/80 mm dan simpan invoice PDF, termasuk dari Riwayat.

Urusan selain kasir (presensi, laporan, pembelian, stok opname, dan sebagainya) ada di aplikasi lain. Batasnya ditulis di [`PLAN.md`](PLAN.md).

## Memasang di komputer kasir

Yang perlu disiapkan:

- Windows 7 SP1 ke atas, 32-bit atau 64-bit. .NET tidak perlu dipasang.
- Akun administrator Windows untuk menjalankan installer.
- Alamat server, misalnya `http://192.168.1.10:3000`.
- Akun GRAND-ERP dengan wewenang `CASHIER`. Akun lain ditolak.

Langkahnya:

1. Jalankan `GRANDEX-<versi>-setup.exe`. Installer belum ditandatangani secara digital, jadi Windows bisa memperingatkan bahwa penerbitnya tidak dikenal.
2. Isi alamat server. Installer langsung mengujinya dan memberi tahu kalau server tidak menjawab.
3. Buka GRANDEX, masuk, lalu pilih printer di **Pengaturan** dan tekan **Cetak tes**.

Untuk memperbarui, jalankan installer versi baru. Alamat server dan pengaturan yang lama tetap dipakai.

Pemasangan tanpa layar, dari Command Prompt administrator:

```
GRANDEX-1.0.0-setup.exe /VERYSILENT /SERVER=http://192.168.1.10:3000
```

### Windows 7 dan 8.1

Dua komponen ini harus ada; installer memberi tahu kalau belum:

| Windows | Yang diperlukan |
|---------|-----------------|
| 7 SP1 | KB3063858 ([64-bit](https://www.microsoft.com/download/details.aspx?id=47442), [32-bit](https://www.microsoft.com/download/details.aspx?id=47409)) dan Visual C++ 2015-2019 ([64-bit](https://aka.ms/vs/16/release/vc_redist.x64.exe), [32-bit](https://aka.ms/vs/16/release/vc_redist.x86.exe)) |
| 8.1 | Visual C++ 2015-2019 |

Kalau alamat servernya `https://`, Windows 7 juga perlu TLS 1.2 yang sudah diaktifkan.

> GRANDEX belum dicoba di Windows 7 atau 8.1 sungguhan. Coba di satu komputer dulu sebelum dipasang di banyak toko.

### Mengganti alamat server

Jalankan installer lagi dan isi alamat yang baru, atau sunting `C:\Program Files\GRANDEX\appsettings.json` sebagai administrator lalu buka ulang aplikasinya. Alamat ini sengaja tidak ada di layar kasir.

### Printer

Struk dicetak lewat driver Windows, jadi printer yang sudah terpasang di Windows bisa dipilih. Ukuran kertas dideteksi dari area cetak menurut driver; kalau keliru, pilih 58 mm atau 80 mm di Pengaturan.

## Tombol pintas

| Tombol | Fungsi |
|--------|--------|
| F2 | Cari barang |
| F3 | Riwayat penjualan |
| F4 | Bayar, lalu selesaikan nota |
| F5 | Diskon nota |
| F6 / F7 / F8 | Tunai / QRIS / BON, saat membayar |
| F9 | Pelunasan BON |
| F10 | Tahan nota, atau buka daftar nota tertahan kalau keranjang kosong |
| Esc | Kembali, tutup panel, atau mulai transaksi baru |
| Ctrl+P / Ctrl+S | Cetak struk / simpan invoice PDF, setelah nota selesai |

## Kalau ada masalah

- **"Tidak terhubung" di bawah nama kasir:** server tidak terjangkau. Periksa jaringan dan servernya; tandanya hilang sendiri setelah tersambung.
- **"Status nota belum pasti":** koneksi putus saat nota disimpan. Jangan buat transaksi ulang; tekan **Coba lagi** setelah tersambung.
- **Selain itu:** lihat log hari itu, dan sebutkan nomor versi yang tampil di Pengaturan.

Berkas di komputer kasir, terpisah untuk setiap akun Windows:

| Letak | Isi |
|-------|-----|
| `%LocalAppData%\GRANDEX\log` | Log harian, dihapus sendiri setelah 30 hari. Password, token, dan kata yang dicari tidak dicatat. |
| `%LocalAppData%\GRANDEX\pengaturan.json` | PPN, printer, dan ukuran kertas |
| `%LocalAppData%\GRANDEX\parkir.json` | Nota yang sedang ditahan |
| `%LocalAppData%\GRANDEX\sesi.dat` | Sesi masuk terenkripsi, berlaku 18 jam |
| `Documents\GRANDEX\Invoice` | Invoice PDF |

Melepas GRANDEX dari Windows tidak menghapus berkas-berkas ini.

## Mengembangkan

Perlu Windows, .NET SDK 11, dan .NET 6 Desktop Runtime. Kodenya memakai C# terbaru, tetapi aplikasinya berjalan di .NET 6 supaya tetap bisa dipakai di Windows 7.

```
dotnet run
dotnet test tests/GRANDEX.Tests
```

Alamat server untuk pengembangan ada di `appsettings.json`, bawaannya `http://127.0.0.1:3000`.

| Folder | Isi |
|--------|-----|
| `Api` | Panggilan ke server; semuanya lewat `ErpHttp` |
| `Models` | Bentuk data dari kontrak API |
| `Services` | Sesi, printer, invoice, log, dan penyimpanan di komputer kasir |
| `ViewModels`, `Views` | Layar dan perilakunya (WPF, MVVM) |
| `Controls`, `Themes` | Komponen dan gaya tampilan |
| `rilis` | Pembuat installer |

GitHub Actions menjalankan build dan test di setiap PR.

### Merilis versi baru

1. Naikkan `<Version>` di `GRANDEX.csproj`.
2. Pasang Inno Setup 6, cukup sekali: `winget install JRSoftware.InnoSetup`.
3. Jalankan `powershell -ExecutionPolicy Bypass -File rilis\buat.ps1`.

Installer-nya ada di `artifacts\GRANDEX-<versi>-setup.exe`.

`AppId` di `rilis\grandex.iss` jangan diubah. Dengan id itulah Windows mengenali versi baru sebagai pembaruan.
