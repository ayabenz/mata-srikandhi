# Implementation roadmap

- P0: Local Docker Compose, health/jobs/blocking snapshots and frontend (initial scaffold).
- P1: Verify Docker build, real SQL connectivity, validate required permissions and SQL versions.
- P2: Encrypted multi-server config, CRUD interface, per-instance collector isolation.
- P3: Improve SQL Agent step/runs and timezone correctness; add deduplicated execution history.
- P4: Head blocker chain + sleeping open transactions + detailed lock evidence.
- P5: Extended Events deadlock and blocked process report ingestion.
- P6: Incident correlation with verified job/session linkage, not timestamp-only association.
- P7: Search, historical trends, alerts, retention, RBAC and end-to-end validation.
