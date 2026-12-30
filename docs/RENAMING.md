# Migrating a local installation to TriNetra

The GitHub repository and application have been renamed from **Mata Srikandhi** (`ayabenz/mata-srikandhi`) to **TriNetra** (`ayabenz/trinetra`).

## Preserve existing PostgreSQL data

The previous default Docker Compose project name was `mata-srikandhi`, producing the volume `mata-srikandhi_sentinel_pg`. The new project name is `trinetra`, and its default volume name is `trinetra_sentinel_pg`.

1. Inspect existing volumes: `docker volume ls`.
2. **Do not run `docker compose down -v`**. Stop the old stack without deleting its volume: from the old project directory, `docker compose -p mata-srikandhi down`.
3. Keep the original `.env` values for `POSTGRES_PASSWORD` and `MONITOR_ENCRYPTION_KEY`. Add this line to `.env` if the existing volume is `mata-srikandhi_sentinel_pg`:
   ```dotenv
   TRINETRA_PG_VOLUME=mata-srikandhi_sentinel_pg
   ```
4. Update the Git remote after the GitHub repository rename: `git remote set-url origin https://github.com/ayabenz/trinetra.git` and `git pull origin main`.
5. Run `docker compose -f compose.yaml -f compose.ghcr.yaml pull` then `docker compose -f compose.yaml -f compose.ghcr.yaml up -d --no-build`.

The variable `TRINETRA_PG_VOLUME` is an explicit compatibility setting. It lets TriNetra mount the *same* existing PostgreSQL volume instead of silently creating an empty one. If your previous project name differed, use the actual volume name from `docker volume ls`. Ensure no old Postgres container is still using that volume when starting TriNetra.

If this is a **fresh** installation, leave `TRINETRA_PG_VOLUME` unset, and the new name `trinetra_sentinel_pg` will be used.

## GitHub Container Registry

New builds publish these three GHCR packages:

- `ghcr.io/ayabenz/trinetra-frontend:latest`
- `ghcr.io/ayabenz/trinetra-backend:latest`
- `ghcr.io/ayabenz/trinetra-collector:latest`

Previous GHCR package names are **not** renamed automatically. After the new workflow succeeds, use the TriNetra images. Image history in the old registry packages can be retained separately until you decide to delete it.
