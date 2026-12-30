# TriNetra Windows Collector — setup otomatis

Jalankan dari PowerShell Administrator: `powershell -ExecutionPolicy Bypass -File .\scripts\setup-windows.ps1 -ServiceAccount "DOMAIN\svc_trinetra"`.

Skrip secara otomatis melakukan git pull, memeriksa workflow sukses untuk commit yang sama, memasang GitHub CLI via winget jika dibutuhkan, login GitHub via browser satu kali bila belum terautentikasi, download artifact Windows dari Actions, hentikan Docker collector, pull image GHCR dengan tag SHA commit, up Docker tanpa collector, memeriksa backend/PostgreSQL, dan menginstal atau memperbarui Windows Service.

Tidak perlu download manual. Password akun service akan diminta lewat prompt kredensial pada instalasi pertama. Jangan ganti POSTGRES_PASSWORD atau MONITOR_ENCRYPTION_KEY. Jangan hapus volume trinetra_sentinel_pg.

Skrip berhenti bila build commit terbaru belum sukses daripada memasang versi yang salah. Jalankan ulang ketika workflow selesai. Parameter -SkipGitPull tersedia untuk checkout yang sudah sinkron.
