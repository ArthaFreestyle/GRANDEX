# Rencana Lanjutan GRANDEX (Aplikasi Kasir)

Disusun 24 Desember 2026 dari perbandingan kode di branch `kasir-diskon-bon-stok` dengan kontrak `openapi.yaml`.

## Yang sudah ada

- Masuk, pilih konteks/wewenang, refresh token otomatis, keluar (`SesiKasir`, `AuthHandler`).
- Sesi tersimpan terenkripsi (DPAPI) di `%LocalAppData%\GRANDEX\sesi.dat`: aplikasi yang dibuka lagi langsung masuk ke ruang terakhir, paling lama 18 jam sejak kredensial diketik. Keluar menghapusnya.
- Pilih ruang, katalog POS (`/pos/product`) dengan stok yang diperbarui berkala.
- Keranjang: qty, diskon per baris, ubah harga lewat keypad, scan.
- Bayar Tunai / QRIS / BON (KREDIT + pelanggan), daftar pelanggan baru dari meja.
- Draft → posting yang aman diulang (`StatusBelumPastiException`).
- PPN dan tarif yang bisa diatur, pembulatan, cetak struk 58/80 mm.
- Riwayat nota: filter periode/status/cari, detail nota.
- **Sprint 1 (selesai):**
  - cetak ulang struk (bertanda SALINAN) dari Riwayat;
  - invoice A4 dalam PDF dari layar sukses dan dari Riwayat, disimpan di `Documents\GRANDEX\Invoice` lalu langsung dibuka;
  - diskon nota dalam rupiah, yang ikut mengurangi DPP sebelum PPN dihitung;
  - cek plafon kredit sebelum BON diposting;
  - tombol pintas keyboard;
  - proyek test `tests/GRANDEX.Tests` dengan 39 test.
- **Sprint 2 (selesai):**
  - pelunasan BON (F9) beserta cetak kuitansinya;
  - filter Riwayat per jenis pembayaran dan status bayar BON;
  - tahan dan lanjutkan nota (F10), disimpan di `%LocalAppData%\GRANDEX\parkir.json`.

## Yang kurang

### Prioritas 1: inti kasir

| # | Fitur | Keterangan | Endpoint |
|---|-------|------------|----------|
| 1 | ✅ **Cetak ulang struk dari Riwayat** | Detail nota sudah tampil, tapi belum ada tombol cetak. `DokumenStruk` bisa dipakai ulang dari `NotaRiwayat`. | `GET /penjualan/{id}` |
| 2 | ✅ **Diskon nota (diskon total)** | `PenjualanRequest`/`PenjualanPatch` belum mengirim `diskon_nota`, padahal kontrak mendukungnya. Tambah mode "Diskon nota" di keypad tahap bayar, dan validasi bahwa diskon tidak melebihi subtotal. | `POST/PATCH /penjualan` |
| 3 | ✅ **Plafon kredit saat BON** | Model `Pelanggan` belum membawa plafon dan piutang berjalan. Saat ini kasir baru tahu ditolak setelah posting. Tampilkan sisa plafon saat memilih pelanggan dan beri peringatan sebelum bayar. | `GET /pelanggan/{id}`, `GET /pelanggan/{id}/piutang` |
| 4 | ✅ **Pelunasan BON (penerimaan pembayaran)** | Panel F9: pilih pelanggan, nota terbuka urut terlama, uang diterima dibagi otomatis (bisa diubah per nota), sisa jadi titipan. Tunai/transfer; GIRO sengaja ditinggal untuk keuangan. Draft yang belum disahkan ditampilkan agar tidak dicatat dua kali. Kuitansi 58/80 mm dicetak setelah draft disimpan atau dari daftar draft, dan menyebut bahwa pelunasannya menunggu disahkan. | `POST /penerimaan-pembayaran`, `PUT /{id}/alokasi`, `GET /pelanggan/{id}/piutang` |
| 5 | ✅ **Filter Riwayat per jenis & status bayar** | Kontrak punya `jenis_pembayaran` dan `status_pembayaran`. Berguna untuk melihat BON yang belum lunas. Status bayar hanya muncul saat BON dipilih; satu status per kali karena kontrak hanya menerima satu nilai. | `GET /penjualan` |
| 6 | ✅ **Tahan / lanjutkan transaksi (parkir nota)** | Disimpan di komputer kasir, bukan sebagai DRAFT di server: kontrak tidak punya cara membuang draft penjualan, jadi yang batal dibeli akan menumpuk. Akibatnya nota hanya bisa dilanjutkan di komputer yang sama. Stok tidak ditahan; harga mengikuti katalog terbaru saat dilanjutkan. | — |

### Prioritas 2: operasional harian

| # | Fitur | Keterangan | Endpoint |
|---|-------|------------|----------|
| 10 | ✅ **Shortcut keyboard** | F2 cari, F3 riwayat, F4 bayar/selesai, F5 diskon nota, F6 tunai, F7 QRIS, F8 BON, F9 pelunasan BON, F10 tahan/lanjutkan nota, Esc kembali/transaksi baru, Ctrl+P cetak struk, Ctrl+S invoice PDF. | — |

### Prioritas 3: kontrak & backend

| # | Hal | Keterangan |
|---|-----|------------|
| 11 | **QRIS belum dibedakan dari tunai** | Saat ini QRIS dikirim sebagai `TUNAI` (lihat `KasirViewModel.SusunNota`). Ajukan ke backend field `metode_bayar` (TUNAI/QRIS/…) agar laporan dan rekap shift akurat. |
| 12 | **Uang diterima & kembalian tidak tersimpan** | Hanya ada di struk. Untuk audit laci, usulkan field `uang_diterima` ke backend. |
| 13a | **Nama kasir di nota** | `Penjualan` hanya punya `created_by` (id). Salinan struk dan invoice dari Riwayat jadi tidak menyebut kasir. Usulkan `nama_pembuat` seperti di `Pelanggan`. |
| 13b | **Draft penjualan tidak bisa dibuang** | Tidak ada `DELETE /penjualan/{id}`, dan `batal` hanya untuk nota `POSTED`. Kalau nota yang ditahan perlu bisa dilanjutkan dari komputer kasir lain, usulkan endpoint ini lebih dulu. |

### Prioritas 4: kualitas & rilis

| # | Hal | Keterangan |
|---|-----|------------|
| 14 | ✅ **Unit test** (tahap awal) | Belum ada proyek test. Mulai dari logika murni: perhitungan subtotal/diskon/PPN/pembulatan, `UangCepat`, `PenjualanApi.PostingAsync` (posting ulang, 409, jawaban hilang), `SesiKasir.PerbaruiTokenAsync` (refresh bersamaan). `IPenjualanApi`/`IProdukApi`/`IPelangganApi` sudah berupa interface, jadi mudah di-mock. |
| 15 | ✅ **Logging ke berkas** | `LogBerkas` menulis satu berkas per hari ke `%LocalAppData%\GRANDEX\log`, disimpan 30 hari. Isinya galat API, posting yang berhasil atau statusnya belum pasti, barang yang hilang atau ganda di katalog, sesi, printer, invoice, dan galat yang mematikan aplikasi. Password, token, isi permintaan, dan kata yang dicari tidak ikut dicatat. |
| 16 | ✅ **Penanganan koneksi putus** | Tanda "Tidak terhubung" di bawah nama kasir selama server tidak terjangkau (`StatusKoneksi`). Diketahui dari permintaan biasa dan dari `/health`: tiap 15 detik saat sepi, tiap 5 detik selama putus. Begitu tersambung, stok diambil ulang kalau keranjang kosong. Mode offline penuh tidak disarankan karena stok dan nomor nota dikelola server. |
| 18 | ✅ **Paket rilis** | `rilis\buat.ps1` membuat satu installer (Inno Setup 6) untuk Windows 7 SP1 ke atas, 32-bit dan 64-bit, tanpa perlu memasang .NET. Naikkan `<Version>` di `GRANDEX.csproj` setiap rilis; versinya tampil di Pengaturan. Alamat server diisi saat pemasangan dan diuji ke `/health`, dan pembaruan mempertahankannya; tidak ada di layar kasir karena karyawan tidak perlu mengubahnya (dulu #17). Belum dicoba di Windows 7 sungguhan. Installer belum ditandatangani, jadi SmartScreen bisa memberi peringatan. |
| 19 | ✅ **CI** | GitHub Actions (`.github/workflows/ci.yml`): `dotnet build` dan `dotnet test` di Windows, untuk setiap PR dan setiap perubahan di `master`. |
| 20 | ✅ **README** | Cara memasang, kebutuhan Windows 7, printer, letak log dan berkas lain, tombol pintas, dan cara merilis versi baru. |

## Urutan yang disarankan

1. ~~**Sprint 1:** #1 cetak ulang, #2 diskon nota, #3 plafon kredit, #10 shortcut, #14 test untuk perhitungan nota.~~ Selesai, ditambah invoice PDF.
2. ~~**Sprint 2:** #4 pelunasan BON, #5 filter Riwayat, #6 parkir nota.~~ Selesai, ditambah kuitansi pelunasan.
3. ~~**Sprint 3:** #15 logging, #16 penanganan koneksi putus.~~ Selesai.
4. ~~**Rilis:** #18 paket rilis, #19 CI, #20 README.~~ Selesai. Sisanya usulan ke backend: diskusikan #11, #12, #13a, dan #13b dengan tim backend secara paralel.

## Di luar cakupan aplikasi kasir

Modul berikut ada di kontrak tetapi bukan peran `CASHIER` dan sebaiknya tetap di aplikasi admin/inventaris: pembelian, retur, mutasi, pemakaian, saldo awal, stok opname, periode, master data (produk, satuan, supplier, ruang, user, role), pembayaran utang, laporan, dan kanal SIPLah.

Diputuskan 25 Desember 2026: GRANDEX hanya untuk urusan kasir, selain itu masuk aplikasi lain. Yang tadinya ada di rencana ini dan dikeluarkan (nomornya tidak dipakai ulang):

- **#7 Presensi masuk/pulang** (`/presensi/*`).
- **#8 Rekap/tutup kasir per shift.** Yang memakai GRANDEX karyawan, dan rekap tidak berguna bagi mereka.
- **#9 Ganti password sendiri** (`POST /auth/me/password`).
- **#13 Persetujuan batal nota** oleh supervisor. Kasir tetap tidak bisa membatalkan nota dari sini (`RiwayatApi`).
