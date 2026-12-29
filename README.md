# Mata Srikandhi

Local-first **SQL Server Database & SQL Agent Job Monitoring** using **React + TypeScript**, **ASP.NET Core**, **.NET Worker Service**, and **PostgreSQL**.

## Run locally (PowerShell)

1. `Copy-Item .env.example .env`
2. Set `POSTGRES_PASSWORD`, `SQLSERVER_HOST`, `SQLSERVER_PORT`, `SQLSERVER_USER`, `SQLSERVER_PASSWORD` in `.env`.
3. `docker compose up -d --build`
4. Open http://localhost:8080
5. `docker compose logs --tail=100 collector`

Use a dedicated least-privilege monitoring login with appropriate DMV and SQL Agent permissions. SQL Server Agent is unavailable on SQL Server Express.

## API

- `GET /api/health` — API liveness
- `GET /api/overview` — latest SQL Server health snapshot
- `GET /api/jobs` — SQL Agent job snapshots
- `GET /api/blocking` — blocking samples in the last 24 hours
- `GET /api/events` — collection errors

## Safety and limitations

- SQL Server collector performs read-only queries; monitoring history writes go to local PostgreSQL.
- V0.1 monitors one SQL Server target configured via environment variables. Multi-target configuration and RBAC are not implemented.
- Blocking polling may miss short-lived blocking. Deadlock Extended Events ingestion and verified job-to-session correlation are pending.
- SQL Agent dates are local server times; this prototype stores them as UTC without normalization. Do not interpret their cross-server time correlation as accurate until this is fixed.
- Do not expose this development dashboard publicly. SQL statements and collector errors may include sensitive details.
- Dashboard shows actual collected data or empty states, not synthetic metrics.
- Local Docker builds and end-to-end SQL Server connectivity still require validation on your PC.

## Maintenance

- `docker compose ps`
- `docker compose logs --tail=100 collector`
- `docker compose down` preserves PostgreSQL volume
- `docker compose down -v` deletes the monitoring database volume

See `docs/NEXT_STEPS.md` for remaining work.
