# Selira

Selira adalah widget kecil untuk Windows yang menampilkan jam, cuaca, baterai, lagu yang sedang diputar beserta liriknya, dan daftar tugas. Saat tidak dipakai, widget mengecil di tepi layar.

Versi 0.6, masih tahap uji coba. Berkas dan jendela aplikasinya masih bernama "Widget".

## Yang dibutuhkan

- Windows 11 64-bit. Windows 10 versi 2004 ke atas seharusnya bisa, tetapi belum pernah dicoba.
- **.NET 8 Desktop Runtime (x64)** dari Microsoft, gratis.
- Internet untuk cuaca dan lirik. Fitur lainnya tetap jalan tanpa internet.

## Pemasangan

1. **Pasang .NET 8.** Buka [halaman unduhan .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0), cari bagian **.NET Desktop Runtime**, lalu unduh dan pasang versi **x64** untuk Windows. Lewati langkah ini kalau sudah punya.
2. **Unduh widgetnya.** Ambil `Widget.exe` dari [halaman Releases](../../releases/latest).
3. **Simpan di folder tetap**, misalnya `Documents\Widget`. Jangan dijalankan dari folder Downloads kalau nanti mau dipindah, karena fitur buka otomatis mengingat letak berkasnya.
4. **Klik dua kali `Widget.exe`.** Widget muncul di bagian atas layar.

Windows mungkin menampilkan peringatan **"Windows protected your PC"** karena aplikasi ini belum punya tanda tangan digital. Kalau berkasnya memang dari halaman Releases di atas dan kamu memercayainya, klik **More info**, lalu **Run anyway**.

## Pengaturan pertama

1. Arahkan kursor ke widget, lalu klik untuk membuka panel.
2. Di bagian cuaca, klik **Pilih kota**, ketik nama kotamu, lalu klik hasilnya.
3. Klik ikon gerigi untuk membuka **Pengaturan**, lalu pilih tema, posisi, dan bagian yang mau ditampilkan.
4. Kalau mau widget terbuka sendiri, nyalakan **Buka otomatis saat Windows dinyalakan**.

## Cara memakai

| Yang ingin dilakukan | Caranya |
|---|---|
| Membuka tampilan kecil | Arahkan kursor ke bagian kecil di tepi layar |
| Membuka panel | Klik widget, atau klik ikonnya di tray |
| Menutup panel | Tekan Esc, klik panah di kanan atas, atau klik di luar panel |
| Memindahkan widget | Tarik widgetnya; posisinya diingat |
| Mengembalikan ke tengah atas | Klik kanan widget → **Kembalikan ke tengah atas** |
| Membuat widget selalu tampil | Klik kanan widget → matikan **Mengecil otomatis** |
| Keluar | Klik kanan widget → **Keluar** |

Ikon tray biasanya ada di balik tanda panah di dekat jam Windows. Widget sembunyi sendiri saat ada game atau video layar penuh.

### Musik

Putar lagu di aplikasi musik atau browser. Widget akan menampilkan judul, sampul, tombol kontrol, dan slider, selama pemutarnya mendukung kontrol media Windows.

- **Pindah posisi lagu:** klik atau tarik slidernya. Untuk Apple Music, jendelanya harus tetap terbuka, tetapi tidak perlu di depan.
- **Lagu dari laptop:** klik ikon daftar di panel, lalu klik ikon folder untuk memilih folder musikmu. Format yang dikenali: MP3, M4A, AAC, FLAC, WAV, WMA, OGG, dan OPUS.

### Lirik

Klik ikon mikrofon di panel saat lagu diputar. Klik salah satu baris untuk melompat ke bagian itu. Kalau waktunya kurang pas, atur dengan tombol − dan + di **Waktu lirik**. Tidak semua lagu punya lirik.

### Tugas dan pengingat

Tugas ada di tempat yang sama dengan cuaca. Geser ke samping, gulir, atau klik panahnya untuk berpindah.

1. Klik **+** atau **Tambah tugas**.
2. Isi nama, tanggal, jam, dan kapan mau diingatkan, lalu klik **Simpan**.
3. Saat pengingat muncul, pilih **Selesai** atau **Tunda 10 menit**.

Pengingat hanya muncul selama laptop menyala dan widget berjalan. Yang terlewat ditampilkan saat widget dibuka lagi.

### Tema

Ada tujuh pilihan: Gelap, Terang, Ikuti Windows, Kustom, Buku, Jendela, dan Kaca. Pada tema Kustom, warna latar dan aksennya bisa kamu pilih sendiri.

## Kalau ada masalah

| Masalah | Yang bisa dicoba |
|---|---|
| Muncul pesan harus memasang .NET | Pastikan yang dipasang **Desktop Runtime 8** versi **x64** |
| Widget tidak terlihat | Cari bagian kecilnya di tepi layar, atau klik ikonnya di tray |
| Cuaca kosong | Pilih kota dulu, lalu periksa internet |
| Lagu tidak muncul | Pastikan lagunya sedang diputar dan **Musik** menyala di Pengaturan |
| Slider tidak memindahkan lagu | Tidak semua pemutar mendukungnya. Untuk Apple Music, buka jendelanya |
| Tidak terbuka otomatis setelah berkasnya dipindah | Buka widget dari tempat barunya, lalu nyalakan lagi pilihannya di Pengaturan |
| Widget terasa berat | Matikan **Efek cuaca bergerak** di Pengaturan |

Kalau masih bermasalah, laporkan lewat tab **Issues**. Sebutkan versi Windows, aplikasi musik yang dipakai, dan langkah sampai masalahnya muncul. Catatan kesalahan ada di `%APPDATA%\Widget\widget.log`; periksa isinya dulu sebelum dibagikan.

## Data dan privasi

- Pengaturan dan tugas disimpan di laptopmu, di folder `%APPDATA%\Widget`.
- Nama kota yang dicari dan koordinat kota pilihanmu dikirim ke [Open-Meteo](https://open-meteo.com) untuk data cuaca.
- Judul, artis, album, dan durasi lagu dikirim ke [LRCLIB](https://lrclib.net) untuk mencari lirik. Matikan **Lirik** di Pengaturan kalau tidak mau.
- Tema Kaca membaca gambar di belakang widget untuk membuat efek kaca. Gambarnya tidak disimpan atau dikirim.

## Memperbarui

Klik kanan widget → **Keluar**, lalu ganti `Widget.exe` lama dengan yang baru di folder yang sama. Pengaturan dan tugasmu tetap ada.

## Menghapus

1. Matikan **Buka otomatis saat Windows dinyalakan** di Pengaturan.
2. Klik kanan widget → **Keluar**, lalu hapus `Widget.exe`.
3. Untuk menghapus pengaturan dan tugas juga, hapus folder `%APPDATA%\Widget`.

## Membangun dari kode

Butuh [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Jalankan di folder proyek:

```powershell
dotnet publish -c Release
```

Hasilnya ada di `dist\Widget.exe`.
