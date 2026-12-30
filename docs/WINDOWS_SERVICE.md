# TriNetra Collector — Windows Service

TriNetra can keep **PostgreSQL, backend, and frontend in Docker**, while running only the collector as a Windows Service. Windows Authentication uses the Windows identity of the service process (not your interactive SSMS identity, unless the service runs as that same account).

## Preconditions

- Windows host can reach the target SQL Server and, for AD identities, its domain controllers. Use SQL Server hostname/FQDN for reliable Windows Authentication/SPN resolution; an IP address may fail Kerberos.
- A domain account (e.g. `DOMAIN\\svc_trinetra`) with Windows **Log on as a service** rights. An interactive Windows login is NOT automatically inherited by the service.
- SQL login for that domain principal and relevant DMV/Agent read permissions. Avoid sysadmin.
- Docker Desktop and `trinetra_sentinel_pg` existing. Keep the current `.env` encryption key and PostgreSQL password.
- Elevated PowerShell for service installation; the service account must be able to read only its own config directory.

## Install

1. Download the **trinetra-windows-collector-<commit>** artifact from the successful GitHub Actions run and extract its `Collector.exe` and companion files to a folder. This is a native Windows build; no local .NET build needed.
2. From repository root, stop the Docker collector using `docker compose -f compose.yaml -f compose.ghcr.yaml stop collector` and `docker compose -f compose.yaml -f compose.ghcr.yaml rm -sf collector`.
3. Start Docker services with `docker compose -f compose.yaml -f compose.ghcr.yaml -f compose.windows-service.yaml up -d --no-build`. This binds PostgreSQL only to Windows localhost port **15432** and disables the Docker collector via a Compose profile.
4. Open an **Administrator PowerShell** and run `powershell -ExecutionPolicy Bypass -File .\\scripts\\install-windows-collector.ps1 -PublishDirectory "C:\\path\\to\\extracted-collector" -ServiceAccount "DOMAIN\\svc_trinetra"`. The installer prompts for the service account password; it does not put it in command-line arguments.
5. Verify `Get-Service TriNetraCollector`, then **Servers → Edit → Authentication: Windows Authentication**, save, and watch the health samples.

## Service configuration

Installer reads `POSTGRES_PASSWORD` and `MONITOR_ENCRYPTION_KEY` from the existing project `.env`, writes `C:\\ProgramData\\TriNetra\\Collector\\appsettings.json`, and restricts its ACL to Administrators, SYSTEM, and the chosen service account.

PostgreSQL connection uses `127.0.0.1:15432`; there is no need to expose PostgreSQL to LAN. The Windows Service account authenticates to SQL Server using `Integrated Security=true`. For SQL Authentication servers it still decrypts and uses stored SQL credentials normally.

**Test Connection on the Docker backend is not a valid Windows Authentication test.** For Windows mode it returns an explanation; actual results come from the Windows collector's scheduled polling.

## Diagnostics

`Get-Service TriNetraCollector`, `Get-WinEvent -LogName Application -MaxEvents 50 | Where-Object ProviderName -like '*TriNetra*'`, and TriNetra's Collector Events / Server Health pages.

The Windows collector artifact is separate from the GHCR images. Keep the old data volume and encryption key. Do not run Docker and Windows collector simultaneously.

## LocalSystem (tanpa password)

Installer dan `setup-windows.ps1` sekarang menggunakan `LocalSystem` sebagai default. Jalankan `powershell -ExecutionPolicy Bypass -File .\\scripts\\setup-windows.ps1` di PowerShell Administrator. Untuk komputer anggota domain, saat koneksi ke SQL Server lain LocalSystem akan diwakili akun komputer `DOMAIN\\NAMA-PC$`. Login Windows pribadi bukan identitasnya. Beri hanya permission monitoring yang diperlukan untuk akun komputer pada SQL Server. Lihat [panduan otomatis](AUTOMATED_SETUP.md).
