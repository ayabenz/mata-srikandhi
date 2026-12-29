# Image build and publish

Workflow: `.github/workflows/build-images.yml`.

- Push to any branch: build validation for frontend, backend and collector.
- Pull request: build validation without registry publishing.
- Push to `main`: build and publish to GHCR with immutable commit SHA tags and mutable `latest`.
- Manual `workflow_dispatch`: build validation; publishing is deliberately limited to pushes to `main`.
- Three parallel matrix jobs use independent Buildx caches to reduce redundant builds.

Images (linux/amd64):

- `ghcr.io/ayabenz/mata-srikandhi-frontend:latest`
- `ghcr.io/ayabenz/mata-srikandhi-backend:latest`
- `ghcr.io/ayabenz/mata-srikandhi-collector:latest`

Each also receives `sha-<full-commit-sha>`.

To run built images on Windows with Docker Desktop:

```powershell
docker compose -f compose.yaml -f compose.ghcr.yaml pull
docker compose -f compose.yaml -f compose.ghcr.yaml up -d --no-build
```

Compose will retain the PostgreSQL container locally. Preserve your `.env` including POSTGRES_PASSWORD and MONITOR_ENCRYPTION_KEY.

Publishing uses the built-in `GITHUB_TOKEN` with `packages: write`. You do **not** need a personal access token. Package visibility may initially be private. If pulling an image returns denied, sign in with a PAT with `read:packages` or change GHCR package visibility under GitHub package settings.

CI only proves image build completion. Real SQL Server access and job/locking correctness require separate integration tests. Never commit credentials to this repository.
