using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Diagnostics;
var builder=Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options=>options.ServiceName="TriNetraCollector");
builder.Services.AddHostedService<MonitoringWorker>();
await builder.Build().RunAsync();
sealed class MonitoringWorker(ILogger<MonitoringWorker> log,IConfiguration config):BackgroundService {
 readonly SemaphoreSlim gate=new(4);
 readonly Dictionary<Guid,DateTime> due=new();
 readonly byte[] key=Convert.FromBase64String(config["MONITOR_ENCRYPTION_KEY"]??throw new InvalidOperationException("MONITOR_ENCRYPTION_KEY missing"));
 readonly string store=config.GetConnectionString("Monitoring")??throw new InvalidOperationException("Monitoring connection required");
 protected override async Task ExecuteAsync(CancellationToken ct) {
  if(key.Length!=32)throw new InvalidOperationException("Encryption key must be 32 bytes");
  while(!ct.IsCancellationRequested) {
   try {await PollAll(ct);} catch(OperationCanceledException)when(ct.IsCancellationRequested){break;} catch(Exception collectorError){log.LogError(collectorError,"Collector scheduling failed");}
   try{await Task.Delay(TimeSpan.FromSeconds(2),ct);}catch(OperationCanceledException){break;}
  }
 }
 record Target(Guid Id,string Host,int Port,string Username,string Secret,bool Encrypt,bool Trust,int Interval,string AuthType);
 string Decrypt(string encoded){
  var raw=Convert.FromBase64String(encoded);
  if(raw.Length<28)throw new InvalidOperationException("Invalid encrypted credential");
  var plain=new byte[raw.Length-28];
  using(var aes=new System.Security.Cryptography.AesGcm(key,16))aes.Decrypt(raw.AsSpan(0,12),raw.AsSpan(28),raw.AsSpan(12,16),plain);
  return System.Text.Encoding.UTF8.GetString(plain);
 }
 async Task PollAll(CancellationToken ct){
  var targets=new List<Target>();
  await using(var c=new NpgsqlConnection(store)){
   await c.OpenAsync(ct);
   await using var q=new NpgsqlCommand("SELECT id,host,port,username,password_cipher,encrypt_connection,trust_certificate,interval_seconds,auth_type FROM monitored_servers WHERE enabled=true",c);
   await using var r=await q.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct))targets.Add(new Target(r.GetGuid(0),r.GetString(1),r.GetInt32(2),r.GetString(3),r.GetString(4),r.GetBoolean(5),r.GetBoolean(6),r.GetInt32(7),r.GetString(8)));
  }
  var active=targets.Select(t=>t.Id).ToHashSet();
  foreach(var id in due.Keys.Where(id=>!active.Contains(id)).ToList())due.Remove(id);
  var now=DateTime.UtcNow;
  var selected=targets.Where(t=>!due.TryGetValue(t.Id,out var next)||next<=now).ToArray();
  foreach(var t in selected)due[t.Id]=now.AddSeconds(t.Interval);
  await Task.WhenAll(selected.Select(async t=>{
   await gate.WaitAsync(ct);
   try{await Poll(t,ct);}
   finally{gate.Release();}
  }));
 }
 async Task Poll(Target t,CancellationToken ct) {
  // Each poll owns its own worker object, preventing cross-server identifier mixing.
  var target=new TargetCollector(store,t.Id.ToString(),t.Host,t.Port,t.Username,t.AuthType=="windows"?"":Decrypt(t.Secret),t.Encrypt,t.Trust,t.AuthType,log);
  await target.Run(ct);
 }
}
sealed class TargetCollector(string store,string server,string host,int port,string username,string password,bool encrypt,bool trust,string authType,ILogger log){
 public async Task Run(CancellationToken ct){
  var b=new SqlConnectionStringBuilder{DataSource=$"tcp:{host},{port}",InitialCatalog="master",Encrypt=encrypt,TrustServerCertificate=trust,ConnectTimeout=5,ApplicationName="TriNetra-ReadOnly"};
  if(authType=="windows")b.IntegratedSecurity=true;
  else if(authType=="sql"){b.UserID=username;b.Password=password;}
  else throw new InvalidOperationException("Unsupported authentication type");
  var sw=Stopwatch.StartNew();
  try {
   await using var sql=new SqlConnection(b.ConnectionString); await sql.OpenAsync(ct);sw.Stop();
   await CollectHealth(sql,sw.Elapsed.TotalMilliseconds,ct);
   await Safely("requests",()=>CollectActiveRequests(sql,ct),ct);
   await Safely("blocking",()=>CollectBlocking(sql,ct),ct);
   await Safely("jobs",()=>CollectJobs(sql,ct),ct);
  }catch(Exception ex)when(ex is not OperationCanceledException) {
   var code=SqlDiagnostics.Classify(ex);
   try{await SaveHealth(code,null,null,null,null,SqlDiagnostics.Guidance(code),ct);}catch(Exception collectorError){log.LogError(collectorError,"Cannot persist health failure");}
   log.LogWarning("SQL Server poll failed for target {Server}: {Code} ({Type}) SQL error {SqlErrorNumber}",server,code,ex.GetType().Name,SqlDiagnostics.SqlErrorNumber(ex));
  }
 }
 async Task Safely(string component,Func<Task> action,CancellationToken ct) {
  try{await action();}catch(Exception ex)when(ex is not OperationCanceledException){
   log.LogWarning("Collection failed for {Server}, {Component}: {Type}, SQL error {SqlErrorNumber}",server,component,ex.GetType().Name,SqlDiagnostics.SqlErrorNumber(ex));
   try{
    await using var c=new NpgsqlConnection(store);await c.OpenAsync(ct);
    await using var q=new NpgsqlCommand("INSERT INTO collector_events(server_name,component,message) VALUES (@s,@c,@m)",c);
    q.Parameters.AddWithValue("s",server);q.Parameters.AddWithValue("c",component);q.Parameters.AddWithValue("m",SqlDiagnostics.Classify(ex));
    await q.ExecuteNonQueryAsync(ct);
   }catch(Exception collectorError){log.LogError(collectorError,"Cannot persist collector event");}
  }
 }
 static SqlCommand Query(SqlConnection sql,string text)=>new(text,sql){CommandTimeout=5};
 async Task CollectHealth(SqlConnection sql,double latency,CancellationToken ct){
  await using var q=Query(sql,"SELECT (SELECT COUNT(*) FROM sys.databases WHERE state=0),(SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id>50),(SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id>0)");
  await using var r=await q.ExecuteReaderAsync(ct);await r.ReadAsync(ct);
  await SaveHealth("online",latency,r.GetInt32(0),r.GetInt32(1),r.GetInt32(2),null,ct);
 }
 async Task SaveHealth(string status,double? latency,int? databases,int? requests,int? blocked,string? error,CancellationToken ct){
  await using var c=new NpgsqlConnection(store);await c.OpenAsync(ct);
  await using var q=new NpgsqlCommand("INSERT INTO health_samples(server_name,status,latency_ms,database_count,active_requests,blocked_requests,error_message) VALUES (@s,@st,@lat,@db,@req,@blocked,@err)",c);
  q.Parameters.AddWithValue("s",server);q.Parameters.AddWithValue("st",status);
  q.Parameters.AddWithValue("lat",(object?)latency??DBNull.Value);q.Parameters.AddWithValue("db",(object?)databases??DBNull.Value);
  q.Parameters.AddWithValue("req",(object?)requests??DBNull.Value);q.Parameters.AddWithValue("blocked",(object?)blocked??DBNull.Value);
  q.Parameters.AddWithValue("err",(object?)error??DBNull.Value);await q.ExecuteNonQueryAsync(ct);
 }
 async Task CollectActiveRequests(SqlConnection sql,CancellationToken ct){
  // Exclude only the collector's own SQL session. Bound output to protect busy servers.
  await using var query=Query(sql,@"SELECT TOP (200) r.session_id,r.status,r.command,
    DB_NAME(r.database_id) AS database_name,s.login_name,s.host_name,s.program_name,
    r.blocking_session_id,r.wait_type,CAST(r.wait_time AS bigint),
    CAST(r.total_elapsed_time AS bigint),CAST(r.cpu_time AS bigint),
    LEFT(txt.text,500) AS sql_preview
    FROM sys.dm_exec_requests r
    LEFT JOIN sys.dm_exec_sessions s ON s.session_id=r.session_id
    OUTER APPLY sys.dm_exec_sql_text(r.sql_handle) txt
    WHERE r.session_id>50 AND r.session_id<>@@SPID
    ORDER BY r.total_elapsed_time DESC");
  var rows=new List<(int sid,string status,string? command,string? database,string? login,string? host,string? program,int blocker,string? wait,long waitMs,long elapsed,long cpu,string? preview)>();
  await using(var reader=await query.ExecuteReaderAsync(ct)){
   while(await reader.ReadAsync(ct))rows.Add((
    reader.GetInt32(0),reader.GetString(1),reader.IsDBNull(2)?null:reader.GetString(2),
    reader.IsDBNull(3)?null:reader.GetString(3),reader.IsDBNull(4)?null:reader.GetString(4),
    reader.IsDBNull(5)?null:reader.GetString(5),reader.IsDBNull(6)?null:reader.GetString(6),
    reader.GetInt32(7),reader.IsDBNull(8)?null:reader.GetString(8),
    reader.GetInt64(9),reader.GetInt64(10),reader.GetInt64(11),
    reader.IsDBNull(12)?null:reader.GetString(12)));
  }
  await using var c=new NpgsqlConnection(store);
  await c.OpenAsync(ct);
  await using var transaction=await c.BeginTransactionAsync(ct);
  // A transaction prevents readers from seeing half-written snapshots.
  await using(var delete=new NpgsqlCommand("DELETE FROM active_request_current WHERE server_name=@s",c,transaction)){
   delete.Parameters.AddWithValue("s",server);
   await delete.ExecuteNonQueryAsync(ct);
  }
  var at=DateTime.UtcNow;
  foreach(var x in rows){
   await using var cmd=new NpgsqlCommand(@"INSERT INTO active_request_current
    (server_name,session_id,sampled_at,request_status,command,database_name,login_name,host_name,program_name,blocking_session_id,wait_type,wait_ms,elapsed_ms,cpu_ms,sql_preview)
    VALUES (@srv,@sid,@at,@st,@cmd,@db,@login,@host,@program,@blocker,@wait,@waitMs,@elapsed,@cpu,@preview)",c,transaction);
   cmd.Parameters.AddWithValue("srv",server);cmd.Parameters.AddWithValue("sid",x.sid);cmd.Parameters.AddWithValue("at",at);
   cmd.Parameters.AddWithValue("st",x.status);cmd.Parameters.AddWithValue("cmd",(object?)x.command??DBNull.Value);
   cmd.Parameters.AddWithValue("db",(object?)x.database??DBNull.Value);cmd.Parameters.AddWithValue("login",(object?)x.login??DBNull.Value);
   cmd.Parameters.AddWithValue("host",(object?)x.host??DBNull.Value);cmd.Parameters.AddWithValue("program",(object?)x.program??DBNull.Value);
   cmd.Parameters.AddWithValue("blocker",x.blocker);cmd.Parameters.AddWithValue("wait",(object?)x.wait??DBNull.Value);
   cmd.Parameters.AddWithValue("waitMs",x.waitMs);cmd.Parameters.AddWithValue("elapsed",x.elapsed);cmd.Parameters.AddWithValue("cpu",x.cpu);
   cmd.Parameters.AddWithValue("preview",(object?)x.preview??DBNull.Value);
   await cmd.ExecuteNonQueryAsync(ct);
  }
  await using(var state=new NpgsqlCommand(@"INSERT INTO active_request_poll_state(server_name,sampled_at,request_count)
   VALUES (@srv,@at,@count) ON CONFLICT(server_name) DO UPDATE SET sampled_at=EXCLUDED.sampled_at,request_count=EXCLUDED.request_count",c,transaction)){
   state.Parameters.AddWithValue("srv",server);state.Parameters.AddWithValue("at",at);state.Parameters.AddWithValue("count",rows.Count);
   await state.ExecuteNonQueryAsync(ct);
  }
  await transaction.CommitAsync(ct);
 }
 async Task CollectBlocking(SqlConnection sql,CancellationToken ct){
  await using var q=Query(sql,@"SELECT r.session_id,r.blocking_session_id,r.wait_type,r.wait_time,r.wait_resource,DB_NAME(r.database_id),s.program_name,s.host_name,s.login_name,txt.text FROM sys.dm_exec_requests r LEFT JOIN sys.dm_exec_sessions s ON s.session_id=r.session_id OUTER APPLY sys.dm_exec_sql_text(r.sql_handle) txt WHERE r.blocking_session_id>0");
  var rows=new List<(int sid,int bid,string? wait,long ms,string? res,string? db,string? program,string? host,string? login,string? sql)>();
  await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))rows.Add((r.GetInt32(0),r.GetInt32(1),r.IsDBNull(2)?null:r.GetString(2),r.GetInt32(3),r.IsDBNull(4)?null:r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:r.GetString(7),r.IsDBNull(8)?null:r.GetString(8),r.IsDBNull(9)?null:r.GetString(9)));
  if(rows.Count==0)return;
  await using var c=new NpgsqlConnection(store);await c.OpenAsync(ct);
  foreach(var x in rows){
   await using var cmd=new NpgsqlCommand("INSERT INTO blocking_snapshots(server_name,session_id,blocking_session_id,wait_type,wait_ms,wait_resource,database_name,program_name,host_name,login_name,statement_text) VALUES (@s,@sid,@bid,@w,@ms,@r,@db,@p,@h,@l,@sql)",c);
   cmd.Parameters.AddWithValue("s",server);cmd.Parameters.AddWithValue("sid",x.sid);cmd.Parameters.AddWithValue("bid",x.bid);
   cmd.Parameters.AddWithValue("w",(object?)x.wait??DBNull.Value);cmd.Parameters.AddWithValue("ms",x.ms);
   cmd.Parameters.AddWithValue("r",(object?)x.res??DBNull.Value);cmd.Parameters.AddWithValue("db",(object?)x.db??DBNull.Value);
   cmd.Parameters.AddWithValue("p",(object?)x.program??DBNull.Value);cmd.Parameters.AddWithValue("h",(object?)x.host??DBNull.Value);
   cmd.Parameters.AddWithValue("l",(object?)x.login??DBNull.Value);cmd.Parameters.AddWithValue("sql",(object?)x.sql??DBNull.Value);
   await cmd.ExecuteNonQueryAsync(ct);
  }
 }
 async Task CollectJobs(SqlConnection sql,CancellationToken ct){
  await using var q=Query(sql,@"SELECT j.job_id,j.name,j.enabled,a.start_execution_date,a.stop_execution_date,CASE WHEN a.start_execution_date IS NOT NULL AND a.stop_execution_date IS NULL THEN 'running' WHEN h.run_status=0 THEN 'failed' WHEN h.run_status=1 THEN 'succeeded' WHEN h.run_status=3 THEN 'cancelled' WHEN h.run_status=2 THEN 'retrying' ELSE 'unknown' END,h.run_status,st.step_name FROM msdb.dbo.sysjobs j LEFT JOIN msdb.dbo.sysjobactivity a ON a.job_id=j.job_id AND a.session_id=(SELECT MAX(session_id) FROM msdb.dbo.syssessions) OUTER APPLY (SELECT TOP(1) run_status FROM msdb.dbo.sysjobhistory h WHERE h.job_id=j.job_id AND h.step_id=0 ORDER BY instance_id DESC) h LEFT JOIN msdb.dbo.sysjobsteps st ON st.job_id=j.job_id AND st.step_id=a.last_executed_step_id");
  var rows=new List<(Guid id,string name,bool enabled,DateTime? start,DateTime? stop,string status,int? outcome,string? step)>();
  await using(var r=await q.ExecuteReaderAsync(ct))while(await r.ReadAsync(ct))rows.Add((r.GetGuid(0),r.GetString(1),r.GetBoolean(2),r.IsDBNull(3)?null:r.GetDateTime(3),r.IsDBNull(4)?null:r.GetDateTime(4),r.GetString(5),r.IsDBNull(6)?null:r.GetInt32(6),r.IsDBNull(7)?null:r.GetString(7)));
  await using var c=new NpgsqlConnection(store);await c.OpenAsync(ct);
  foreach(var x in rows){
   await using var cmd=new NpgsqlCommand("INSERT INTO job_snapshots(server_name,job_id,job_name,enabled,status,started_at,stopped_at,last_run_outcome,current_step) VALUES (@srv,@id,@name,@enabled,@status,@start,@stop,@outcome,@step)",c);
   cmd.Parameters.AddWithValue("srv",server);cmd.Parameters.AddWithValue("id",x.id);cmd.Parameters.AddWithValue("name",x.name);cmd.Parameters.AddWithValue("enabled",x.enabled);cmd.Parameters.AddWithValue("status",x.status);
   cmd.Parameters.AddWithValue("start",x.start.HasValue?(object)DateTime.SpecifyKind(x.start.Value,DateTimeKind.Utc):DBNull.Value);
   cmd.Parameters.AddWithValue("stop",x.stop.HasValue?(object)DateTime.SpecifyKind(x.stop.Value,DateTimeKind.Utc):DBNull.Value);
   cmd.Parameters.AddWithValue("outcome",(object?)x.outcome??DBNull.Value);cmd.Parameters.AddWithValue("step",(object?)x.step??DBNull.Value);
   await cmd.ExecuteNonQueryAsync(ct);
  }
 }
}
