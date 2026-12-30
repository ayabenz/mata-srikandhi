using Npgsql;
var builder = WebApplication.CreateBuilder(args);
var cs = builder.Configuration.GetConnectionString("Monitoring") ?? throw new InvalidOperationException("Monitoring storage missing");
builder.Services.AddSingleton(NpgsqlDataSource.Create(cs));
var app = builder.Build();
// PostgreSQL can briefly refuse connections during container/database initialization.
// Retry only startup initialization; do not crash-loop on a transient dependency race.
var monitoringDb=app.Services.GetRequiredService<NpgsqlDataSource>();
for(var attempt=1; ;attempt++){
 try {
  await ServerManagement.Init(monitoringDb);
  break;
 } catch (Npgsql.NpgsqlException ex) when (attempt<20) {
  app.Logger.LogWarning("PostgreSQL not ready (startup attempt {Attempt}/20): {ExceptionType}",attempt,ex.GetType().Name);
  await Task.Delay(TimeSpan.FromSeconds(Math.Min(attempt*2,10)));
 } catch (System.Net.Sockets.SocketException) when (attempt<20) {
  app.Logger.LogWarning("PostgreSQL socket not ready (startup attempt {Attempt}/20)",attempt);
  await Task.Delay(TimeSpan.FromSeconds(Math.Min(attempt*2,10)));
 }
}
ServerManagement.Map(app);
app.MapGet("/api/health", () => Results.Ok(new { status = "up", utc = DateTimeOffset.UtcNow }));
app.MapGet("/api/overview", async (NpgsqlDataSource db, CancellationToken ct) => {
 await using var c = await db.OpenConnectionAsync(ct);
 await using var cmd = new NpgsqlCommand("SELECT server_name,sampled_at,status,latency_ms,database_count,active_requests,blocked_requests,error_message FROM health_samples ORDER BY sampled_at DESC LIMIT 1",c);
 await using var r = await cmd.ExecuteReaderAsync(ct);
 if (!await r.ReadAsync(ct)) return Results.Ok(new { connected=false, message="No collector samples yet" });
 var sampled=r.GetDateTime(1);
 return Results.Ok(new { connected=r.GetString(2)=="online" && DateTime.UtcNow-sampled<TimeSpan.FromMinutes(2), server=r.GetString(0), sampledAt=sampled, status=r.GetString(2), latencyMs=r.IsDBNull(3)?(double?)null:r.GetDouble(3), databaseCount=r.IsDBNull(4)?(int?)null:r.GetInt32(4), activeRequests=r.IsDBNull(5)?(int?)null:r.GetInt32(5), blockedRequests=r.IsDBNull(6)?(int?)null:r.GetInt32(6), error=r.IsDBNull(7)?null:r.GetString(7) });
});
app.MapGet("/api/jobs",async (NpgsqlDataSource db,CancellationToken ct)=>{
 var items=new List<object>(); await using var c=await db.OpenConnectionAsync(ct);
 await using var cmd=new NpgsqlCommand("SELECT DISTINCT ON (server_name,job_id) server_name,job_id,job_name,enabled,status,started_at,stopped_at,last_run_outcome,current_step,sampled_at FROM job_snapshots ORDER BY server_name,job_id,sampled_at DESC LIMIT 1000",c);
 await using var r=await cmd.ExecuteReaderAsync(ct);
 while(await r.ReadAsync(ct)) items.Add(new { server=r.GetString(0),id=r.GetGuid(1),name=r.GetString(2),enabled=r.GetBoolean(3),status=r.GetString(4),startedAt=r.IsDBNull(5)?(DateTime?)null:r.GetDateTime(5),stoppedAt=r.IsDBNull(6)?(DateTime?)null:r.GetDateTime(6),lastRunOutcome=r.IsDBNull(7)?(int?)null:r.GetInt32(7),currentStep=r.IsDBNull(8)?null:r.GetString(8),sampledAt=r.GetDateTime(9) });
 return Results.Ok(items);
});
app.MapGet("/api/blocking",async(NpgsqlDataSource db,CancellationToken ct)=>{
 var items=new List<object>();await using var c=await db.OpenConnectionAsync(ct);
 await using var cmd=new NpgsqlCommand("SELECT sampled_at,server_name,session_id,blocking_session_id,wait_type,wait_ms,wait_resource,database_name,program_name,host_name,login_name,statement_text FROM blocking_snapshots WHERE sampled_at>now()-interval '24 hours' ORDER BY sampled_at DESC LIMIT 250",c);
 await using var r=await cmd.ExecuteReaderAsync(ct);
 while(await r.ReadAsync(ct))items.Add(new{at=r.GetDateTime(0),server=r.GetString(1),sessionId=r.GetInt32(2),blockerId=r.GetInt32(3),waitType=r.IsDBNull(4)?null:r.GetString(4),waitMs=r.IsDBNull(5)?(long?)null:r.GetInt64(5),resource=r.IsDBNull(6)?null:r.GetString(6),database=r.IsDBNull(7)?null:r.GetString(7),program=r.IsDBNull(8)?null:r.GetString(8),host=r.IsDBNull(9)?null:r.GetString(9),login=r.IsDBNull(10)?null:r.GetString(10),sql=r.IsDBNull(11)?null:r.GetString(11)});
 return Results.Ok(items);
});
app.MapGet("/api/active-requests",async (NpgsqlDataSource db,CancellationToken ct)=>{
 var samples=new List<object>();
 var requests=new List<object>();
 await using var c=await db.OpenConnectionAsync(ct);
 await using(var q=new NpgsqlCommand("SELECT server_name,sampled_at,request_count FROM active_request_poll_state ORDER BY server_name",c))
 await using(var r=await q.ExecuteReaderAsync(ct)){
  while(await r.ReadAsync(ct))samples.Add(new {server=r.GetString(0),sampledAt=r.GetDateTime(1),requestCount=r.GetInt32(2)});
 }
 await using(var q=new NpgsqlCommand(@"SELECT server_name,session_id,sampled_at,request_status,command,database_name,login_name,host_name,program_name,blocking_session_id,wait_type,wait_ms,elapsed_ms,cpu_ms,sql_preview FROM active_request_current ORDER BY elapsed_ms DESC LIMIT 500",c))
 await using(var r=await q.ExecuteReaderAsync(ct)){
  while(await r.ReadAsync(ct))requests.Add(new {
   server=r.GetString(0),sessionId=r.GetInt32(1),sampledAt=r.GetDateTime(2),
   status=r.GetString(3),command=r.IsDBNull(4)?null:r.GetString(4),
   database=r.IsDBNull(5)?null:r.GetString(5),login=r.IsDBNull(6)?null:r.GetString(6),
   host=r.IsDBNull(7)?null:r.GetString(7),program=r.IsDBNull(8)?null:r.GetString(8),
   blockerId=r.GetInt32(9),waitType=r.IsDBNull(10)?null:r.GetString(10),
   waitMs=r.GetInt64(11),elapsedMs=r.GetInt64(12),cpuMs=r.GetInt64(13),
   sqlPreview=r.IsDBNull(14)?null:r.GetString(14)
  });
 }
 return Results.Ok(new{samples,requests,refreshHintSeconds=3});
});
app.MapGet("/api/events",async(NpgsqlDataSource db,CancellationToken ct)=>{
 var items=new List<object>();await using var c=await db.OpenConnectionAsync(ct);
 await using var cmd=new NpgsqlCommand("SELECT created_at,server_name,component,message FROM collector_events ORDER BY created_at DESC LIMIT 50",c);
 await using var r=await cmd.ExecuteReaderAsync(ct);
 while(await r.ReadAsync(ct))items.Add(new{at=r.GetDateTime(0),server=r.GetString(1),component=r.GetString(2),message=r.GetString(3)});
 return Results.Ok(items);
});
app.Run();
