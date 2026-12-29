# SQL Server connection diagnostics

Open **Servers → Edit → Test Connection**. The response includes:

- `stage`: `sql_connection`, `health_query`, or `completed`
- `connected`: whether SQL Server login was established
- `code`: normalized failure category
- `sqlErrorNumber`: numeric SQL Server error when available
- `message`: guidance without raw SQL exception text

If SQL Server connection succeeds but the health query fails, the diagnostic reports `connected=true` and `stage=health_query`. Use the SQL error number with the server administrator to determine the exact cause.

Run `docker compose -f compose.yaml -f compose.ghcr.yaml logs --tail=100 collector` to inspect sanitized collection events and SQL error numbers. Never post credentials or raw connection strings in issue reports.
