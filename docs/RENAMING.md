# Migrasi volume PostgreSQL ke TriNetra

Mulai sekarang nama volume aktif hanya **`trinetra_sentinel_pg`**. Nama lama hanya disebut di petunjuk migrasi, bukan dipakai oleh aplikasi. Docker tidak memiliki operasi untuk mengganti nama volume secara langsung, sehingga data perlu disalin saat PostgreSQL tidak berjalan.

## Memindahkan data lama

1. Pastikan `.env` masih menggunakan nilai `POSTGRES_PASSWORD` dan `MONITOR_ENCRYPTION_KEY` lama. Jangan mengubah kedua nilai tersebut.
2. Periksa volume yang ada: `docker volume ls`.
3. Hentikan stack lama **tanpa `-v`**: `docker compose -p mata-srikandhi down`. Jika stack TriNetra pernah dijalankan, hentikan juga: `docker compose -p trinetra down`.
4. Dari direktori repository, jalankan:
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\scripts\migrate-volume.ps1
   ```
5. Skrip memastikan volume asal ada, volume tujuan belum ada, dan tidak ada container yang memakai volume asal; lalu membuat `trinetra_sentinel_pg` dan menyalin berkas Postgres. Skrip **tidak menghapus volume lama**.
6. Jalankan `docker compose -f compose.yaml -f compose.ghcr.yaml pull` dan `docker compose -f compose.yaml -f compose.ghcr.yaml up -d --no-build`.
7. Verifikasi lewat `docker compose ps`, halaman Servers, dan data histori. Simpan volume lama sampai data di TriNetra terverifikasi.

Jika nama volume asal berbeda, tentukan dengan `-SourceVolume`, misalnya:
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\migrate-volume.ps1 -SourceVolume nama_volume_asal
```

Jika `trinetra_sentinel_pg` **sudah ada**, skrip akan berhenti tanpa menimpanya. Periksa apakah itu sudah berisi data yang ingin dipertahankan. Jangan menghapus volume tujuan secara otomatis.

## Instalasi baru

Tidak perlu migrasi. Buat volume satu kali dengan `docker volume create trinetra_sentinel_pg` sebelum `docker compose up`. Volume ini dideklarasikan sebagai `external: true` agar data yang telah dimigrasikan tetap terpasang tanpa warning dan tidak dihapus oleh Compose.
