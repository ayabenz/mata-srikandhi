# Mata Srikandhi — Multi-server Monitoring

React + TypeScript / ASP.NET Core / .NET Worker / PostgreSQL, running locally with Docker Compose.

## Start

1. `git pull`
2. `Copy-Item .env.example .env` (if no existing .env file)
3. In `.env` configure `POSTGRES_PASSWORD` and `MONITOR_ENCRYPTION_KEY`.
   Generate a secure key on Windows: `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`
4. `docker compose up -d --build`
5. Open http://localhost:8080, select **Servers**, and add as many SQL Server connections as needed.
6. Verify: `docker compose logs --tail=100 collector`.

If you already have an .env file, keep your existing PostgreSQL password to preserve access to the existing volume; add `MONITOR_ENCRYPTION_KEY`. Previous single-target SQLSERVER_* settings are ignored. Add that server through the dashboard. Keep the encryption key backed up securely: losing it makes existing saved SQL Server credentials undecryptable.

## Security

- The server credentials are encrypted with AES-256-GCM in PostgreSQL using a key supplied via environment variable; passwords are never returned by the server configuration API.
- Localhost-only dashboard exposure is essential: V0.2 does **not** implement user authentication or authorization. Do not expose port 8080 over a network, internet or reverse proxy without adding authentication.
- Collector uses SQL Server read-only queries only. Use a dedicated least-privilege SQL login.
- V0.2 does not perform active connection testing before saving a server. Connectivity appears in the per-server health view after the first poll.
- SQL Agent date normalization is pending. Avoid trusting cross-server time comparisons.
- An individual target can be disabled or deleted; collected history remains in storage.
- If a database was already initialized in V0.1, the new `monitored_servers` table is created by the backend at startup without rebuilding its volume.
- Collector supports up to 4 concurrent targets in this initial implementation; per-target poll intervals are configurable (5–300 seconds).
- This is a development preview; Docker build and real SQL Server integration have not yet been verified.

## API

`GET /api/servers`, `POST /api/servers`, `PUT /api/servers/{id}`, `DELETE /api/servers/{id}`, `GET /api/server-health`, plus existing jobs/blocking/history endpoints.
