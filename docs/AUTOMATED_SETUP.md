## Versi Command Prompt (CMD)

Buka **Command Prompt as Administrator** dari folder repository dan jalankan `setup-windows.cmd DATASCRIP\benny_aziz`. Bila ingin mempertahankan akun Windows Service yang sudah terpasang, jalankan `setup-windows.cmd` tanpa parameter.

File CMD meneruskan pekerjaan ke `scripts/setup-windows.ps1`, sehingga semua tahapan tetap otomatis (Git pull, restart skrip terbaru, GitHub artifact, Docker, dan instalasi Windows Service). PowerShell masih digunakan sebagai mesin otomatisasi di balik file CMD; tidak perlu membuka PowerShell secara manual. Exit code kegagalan diteruskan ke CMD.

# TriNetra Windows Collector — setup otomatis

Jalankan dari PowerShell Administrator: `powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1` (default: **LocalSystem**, tanpa password akun service). Untuk akun domain gunakan parameter `-ServiceAccount "DOMAIN\svc_trinetra"`..

Skrip secara otomatis melakukan git pull, memeriksa workflow sukses untuk commit yang sama, memasang GitHub CLI via winget jika dibutuhkan, login GitHub via browser satu kali bila belum terautentikasi, download artifact Windows dari Actions, hentikan Docker collector, pull image GHCR dengan tag SHA commit, up Docker tanpa collector, memeriksa backend/PostgreSQL, dan menginstal atau memperbarui Windows Service.

Tidak perlu download manual. Password akun service akan diminta lewat prompt kredensial pada instalasi pertama. Jangan ganti POSTGRES_PASSWORD atau MONITOR_ENCRYPTION_KEY. Jangan hapus volume trinetra_sentinel_pg.

Skrip berhenti bila build commit terbaru belum sukses daripada memasang versi yang salah. Jalankan ulang ketika workflow selesai. Parameter -SkipGitPull tersedia untuk checkout yang sudah sinkron.

## LocalSystem dan Windows Authentication di SQL Server jaringan

Dalam domain Active Directory, LocalSystem menggunakan **akun komputer** saat mengakses SQL Server jarak jauh: `DOMAIN\NAMA-KOMPUTER$`, bukan Windows login interaktif. Cek nama komputer dan domain dari PC collector dengan `hostname` dan `(Get-CimInstance Win32_ComputerSystem).Domain`. Akun komputer harus terdaftar dan diberi login beserta izin monitoring pada SQL Server. Nama login contoh: `DATASCRIP\PC-TRINETRA$` (ganti sesuai komputer sebenarnya). Untuk SQL Server 2019 ke bawah, admin dapat menjalankan `CREATE LOGIN [DATASCRIP\PC-TRINETRA$] FROM WINDOWS; GRANT VIEW SERVER STATE TO [DATASCRIP\PC-TRINETRA$];` dan memberikan izin `msdb` SQL Agent secara terpisah. SQL Server 2022+ menggunakan `VIEW SERVER PERFORMANCE STATE`. Jangan gunakan `DATASCRIP\benny_aziz` karena itu berbeda dengan identitas LocalSystem. Butuh domain trust, DNS/SPN yang benar, serta koneksi SQL Server berbasis hostname/FQDN.

**Keamanan:** LocalSystem punya hak sangat tinggi pada PC lokal. Untuk produksi dengan prinsip akses minimum, akun service khusus/gMSA lebih aman. Jangan beri `sysadmin` hanya untuk mengatasi gagal autentikasi.

## Mengembalikan akun Windows domain

Jalankan PowerShell Administrator: `powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -ServiceAccount "DATASCRIP\benny_aziz"`. Password diminta lewat prompt kredensial; tidak dimasukkan dalam command line. Pada update berikutnya tanpa parameter, identitas service saat ini dipertahankan. Akun harus memiliki hak Log on as a service dan permission SQL Server yang diperlukan.

## Menjalankan versi script terbaru setelah git pull

Cukup jalankan `powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -ServiceAccount "DATASCRIP\benny_aziz"` dari PowerShell Administrator. Skrip melakukan `git pull --ff-only origin main`. Jika commit berubah, proses lama menjalankan ulang `setup-windows.ps1` yang **baru di-pull** memakai akun dan opsi yang sama, tanpa mengulang `git pull` atau restart berulang. Jika tidak ada perubahan, proses berjalan seperti biasa. Tidak perlu lagi menjalankan `git pull origin main` secara terpisah.
