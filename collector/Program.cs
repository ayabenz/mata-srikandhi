using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Diagnostics;
var builder=Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<MonitoringWorker>();
await builder.Build().RunAsync();
sealed class MonitoringWorker(ILogger<MonitoringWorker> log):BackgroundService {
 readonly string server=Environment.GetEnvironmentVariable("SQLSERVER_HOST")??throw new InvalidOperationException("SQLSERVER_HOST required");
 readonly string store=Environment.GetEnvironmentVariable("ConnectionStrings__Monitoring")??throw new InvalidOperationException("Monitoring connection required");
 protected override async Task ExecuteAsync(CancellationToken ct) {
  var interval=Math.Clamp(int.TryParse(Environment.GetEnvironmentVariable("MONITOR_INTERVAL_SECONDS"),out var s)?s:10,5,300);
  while(!ct.IsCancellationRequested) {
   try {await Poll(ct);} catch(OperationCanceledException)when(ct.IsCancellationRequested){break;} catch(Exception e){log.LogError(e,"Collector poll failed");}
   try{await Task.Delay(TimeSpan.FromSeconds(interval),ct);}catch(OperationCanceledException){break;}
  }
 }
 async Task Poll(CancellationToken ct) {
  var tcp=int.TryParse(Environment.GetEnvironmentVariable("SQLSERVER_PORT"),out var p)?p:1433;
  var b=new SqlConnectionStringBuilder{DataSource=$"tcp:{server},{tcp}",InitialCatalog="master",UserID=Environment.GetEnvironmentVariable("SQLSERVER_USER"),Password=Environment.GetEnvironmentVariable("SQLSERVER_PASSWORD"),Encrypt=bool.TryParse(Environment.GetEnvironmentVariable("SQLSERVER_ENCRYPT"),out var e)?e:true,TrustServerCertificate=bool.TryParse(Environment.GetEnvironmentVariable("SQLSERVER_TRUST_CERTIFICATE"),out var trust)&&trust,ConnectTimeout=5,ApplicationName="MataSrikandhi-ReadOnly"};
  var sw=Stopwatch.StartNew();
  try {
   await using var sql=new SqlConnection(b.ConnectionString); await sql.OpenAsync(ct);sw.Stop();
   await CollectHealth(sql,sw.Elapsed.TotalMilliseconds,ct);
   await Safely("blocking",()=>CollectBlocking(sql,ct),ct);
   await Safely("jobs",()=>CollectJobs(sql,ct),ct);
  }catch(Exception ex)when(ex is not OperationCanceledException) {
   try{await SaveHealth("offline",null,null,null,null,ex.GetType().Name+": "+ex.Message,ct);}catch(Exception e){log.LogError(e,"Cannot persist health failure");}
   log.LogWarning(ex,"SQL Server poll failed");
  }
 }
 async Task Safely(string component,Func<Task> action,CancellationToken ct) {
  try{await action();}catch(Exception ex)when(ex is not OperationCanceledException){
   log.LogWarning(ex,"{Component} collection failed",component);
   try{
    await using var c=new NpgsqlConnection(store);await c.OpenAsync(ct);
    await using var q=new NpgsqlCommand("INSERT INTO collector_events(server_name,component,message) VALUES (@s,@c,@m)",c);
    q.Parameters.AddWithValue("s",server);q.Parameters.AddWithValue("c",component);q.Parameters.AddWithValue("m",(ex.GetType().Name+": "+ex.Message)[..Math.Min(1000,ex.GetType().Name.Length+2+ex.Message.Length)]);
    await q.ExecuteNonQueryAsync(ct);
   }catch(Exception e){log.LogError(e,"Cannot persist collector event");}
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
   cmd.Parameters.AddWithValue("start",x.start.HasValue?DateTime.SpecifyKind(x.start.Value,DateTimeKind.Utc):DBNull.Value);
   cmd.Parameters.AddWithValue("stop",x.stop.HasValue?DateTime.SpecifyKind(x.stop.Value,DateTimeKind.Utc):DBNull.Value);
   cmd.Parameters.AddWithValue("outcome",(object?)x.outcome??DBNull.Value);cmd.Parameters.AddWithValue("step",(object?)x.step??DBNull.Value);
   await cmd.ExecuteNonQueryAsync(ct);
  }
 }
}
