# TriNetra — Multi-server SQL Server Monitoring

React + TypeScript / ASP.NET Core / .NET Worker / PostgreSQL, running locally with Docker Compose.

Repository: https://github.com/ayabenz/trinetra

## Start using prebuilt GHCR images (no local build)

1. Clone `https://github.com/ayabenz/trinetra.git` or update your existing Git remote.
2. Create `.env` from `.env.example` only if you do not already have one.
3. Set `POSTGRES_PASSWORD` and `MONITOR_ENCRYPTION_KEY` in `.env`. Generate an encryption key with PowerShell: `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`.
4. For a fresh installation, create the named persistent volume once: `docker volume create trinetra_sentinel_pg`. For an existing installation, reuse the already migrated volume; do not recreate or delete it.
5. Run `docker compose -f compose.yaml -f compose.ghcr.yaml pull`.
6. Run `docker compose -f compose.yaml -f compose.ghcr.yaml up -d --no-build`.
7. Open http://localhost:8080 and configure servers in **Servers**.

Images: `ghcr.io/ayabenz/trinetra-frontend`, `ghcr.io/ayabenz/trinetra-backend`, and `ghcr.io/ayabenz/trinetra-collector`.

To build directly from source instead, use `docker compose up -d --build`.

## Windows Authentication / Windows Service collector

For Windows integrated SQL Server authentication, run the collector as a Windows Service while keeping UI/API/PostgreSQL in Docker. See [Windows Service setup](docs/WINDOWS_SERVICE.md). The collector Windows build is distributed as a GitHub Actions artifact (not a Docker image).

## Existing installations — preserve database history and saved credentials

**Changing the Compose project name changes its default Docker volume names.** TriNetra uses the project name `trinetra` and a fixed external PostgreSQL volume `trinetra_sentinel_pg`, which is never automatically deleted by Compose.  To migrate an existing PostgreSQL volume to `trinetra_sentinel_pg`, follow [the migration guide](docs/RENAMING.md) **before** starting the new stack.

Keep the old `POSTGRES_PASSWORD` and `MONITOR_ENCRYPTION_KEY` intact. The key is needed to decrypt stored server credentials.

## Security

- SQL Server passwords are encrypted with AES-256-GCM in PostgreSQL; password values are never returned by the server management API.
- Dashboard access is bound to localhost. Authentication/RBAC are not yet implemented; do not expose port 8080 to the public internet.
- Use dedicated least-privilege SQL Server credentials. Test Connection is available on the Servers page.
- Collector uses read-only SQL Server monitoring queries.
- Collector polls up to 4 targets concurrently and supports intervals from 5 to 300 seconds.
- Active Requests shows the latest bounded (200 requests per server) DMV snapshot, refreshed in the UI every 3 seconds. Sampling frequency follows the server polling interval; it is near-real-time, not a continuous SQL Server stream. This feature is independent of SQL Agent permissions. Query previews may contain sensitive SQL.
- SQL Agent timestamp timezone normalization is not yet complete.

## API

`GET /api/servers`, `POST /api/servers`, `PUT /api/servers/{id}`, `DELETE /api/servers/{id}`, `POST /api/servers/test`, `GET /api/server-health`, plus job, blocking, and event endpoints.
