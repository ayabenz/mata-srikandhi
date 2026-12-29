CREATE TABLE IF NOT EXISTS health_samples (
  id BIGSERIAL PRIMARY KEY,
  sampled_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  server_name TEXT NOT NULL,
  status TEXT NOT NULL,
  latency_ms DOUBLE PRECISION,
  database_count INTEGER,
  active_requests INTEGER,
  blocked_requests INTEGER,
  error_message TEXT
);
CREATE INDEX IF NOT EXISTS ix_health_samples_server_time ON health_samples(server_name, sampled_at DESC);
CREATE TABLE IF NOT EXISTS job_snapshots (
  id BIGSERIAL PRIMARY KEY,
  sampled_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  server_name TEXT NOT NULL,
  job_id UUID NOT NULL,
  job_name TEXT NOT NULL,
  enabled BOOLEAN NOT NULL,
  status TEXT NOT NULL,
  started_at TIMESTAMPTZ,
  stopped_at TIMESTAMPTZ,
  last_run_outcome INTEGER,
  current_step TEXT
);
CREATE INDEX IF NOT EXISTS ix_job_snapshots_time ON job_snapshots(sampled_at DESC);
CREATE INDEX IF NOT EXISTS ix_job_snapshots_job ON job_snapshots(server_name,job_id,sampled_at DESC);
CREATE TABLE IF NOT EXISTS blocking_snapshots (
  id BIGSERIAL PRIMARY KEY,
  sampled_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  server_name TEXT NOT NULL,
  session_id INTEGER NOT NULL,
  blocking_session_id INTEGER NOT NULL,
  wait_type TEXT,
  wait_ms BIGINT,
  wait_resource TEXT,
  database_name TEXT,
  program_name TEXT,
  host_name TEXT,
  login_name TEXT,
  statement_text TEXT
);
CREATE INDEX IF NOT EXISTS ix_blocking_snapshots_time ON blocking_snapshots(sampled_at DESC);
CREATE TABLE IF NOT EXISTS collector_events (
  id BIGSERIAL PRIMARY KEY,
  created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
  server_name TEXT NOT NULL,
  component TEXT NOT NULL,
  message TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_collector_events_time ON collector_events(created_at DESC);
