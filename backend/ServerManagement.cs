using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using System.Diagnostics;
using Npgsql;
using NpgsqlTypes;

public static class ServerManagement {
 public record TargetRequest(string Name,string Host,int Port,string Username,string? Password,bool Encrypt,bool TrustCertificate,bool Enabled,int IntervalSeconds,string AuthType="sql");
 public static async Task Init(NpgsqlDataSource db) {
  await using var c=await db.OpenConnectionAsync();
  await using var cmd=new NpgsqlCommand(@"CREATE TABLE IF NOT EXISTS monitored_servers (
    id UUID PRIMARY KEY, name TEXT NOT NULL UNIQUE, host TEXT NOT NULL, port INTEGER NOT NULL,
    username TEXT NOT NULL, password_cipher TEXT NOT NULL, encrypt_connection BOOLEAN NOT NULL DEFAULT true,
    trust_certificate BOOLEAN NOT NULL DEFAULT false, enabled BOOLEAN NOT NULL DEFAULT true,
    interval_seconds INTEGER NOT NULL DEFAULT 10, updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
  )",c);
  await cmd.ExecuteNonQueryAsync();
  await using var upgrade=new NpgsqlCommand("ALTER TABLE monitored_servers ADD COLUMN IF NOT EXISTS auth_type TEXT NOT NULL DEFAULT 'sql'",c);
  await upgrade.ExecuteNonQueryAsync();
  // Latest active-request snapshot per monitored server. Keep bounded, not historical.
  await using var requestTables=new NpgsqlCommand(@"
    CREATE TABLE IF NOT EXISTS active_request_poll_state (
      server_name TEXT PRIMARY KEY, sampled_at TIMESTAMPTZ NOT NULL, request_count INTEGER NOT NULL
    );
    CREATE TABLE IF NOT EXISTS active_request_current (
      server_name TEXT NOT NULL, session_id INTEGER NOT NULL, sampled_at TIMESTAMPTZ NOT NULL,
      request_status TEXT NOT NULL, command TEXT, database_name TEXT,
      login_name TEXT, host_name TEXT, program_name TEXT,
      blocking_session_id INTEGER NOT NULL, wait_type TEXT,
      wait_ms BIGINT NOT NULL, elapsed_ms BIGINT NOT NULL, cpu_ms BIGINT NOT NULL,
      sql_preview TEXT, PRIMARY KEY(server_name,session_id)
    );
    CREATE INDEX IF NOT EXISTS ix_active_request_current_server ON active_request_current(server_name);
  ",c);
  await requestTables.ExecuteNonQueryAsync();
 }
 static byte[] Key() {
  var raw=Environment.GetEnvironmentVariable("MONITOR_ENCRYPTION_KEY") ?? throw new InvalidOperationException("MONITOR_ENCRYPTION_KEY is required");
  var key=Convert.FromBase64String(raw);
  if(key.Length!=32)throw new InvalidOperationException("MONITOR_ENCRYPTION_KEY must contain 32 bytes");
  return key;
 }
 static string Decrypt(string encoded) {
  var bytes=Convert.FromBase64String(encoded);
  if(bytes.Length<28) throw new CryptographicException("Invalid encrypted credentials");
  var plain=new byte[bytes.Length-28];
  using(var aes=new AesGcm(Key(),16)) aes.Decrypt(bytes.AsSpan(0,12),bytes.AsSpan(28),bytes.AsSpan(12,16),plain);
  return System.Text.Encoding.UTF8.GetString(plain);
 }
 static string Encrypt(string plain) {
  var nonce=RandomNumberGenerator.GetBytes(12);var data=System.Text.Encoding.UTF8.GetBytes(plain);
  var cipher=new byte[data.Length];var tag=new byte[16];
  using(var aes=new AesGcm(Key(),16))aes.Encrypt(nonce,data,cipher,tag);
  return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
 }
 static bool Valid(TargetRequest t)=>!string.IsNullOrWhiteSpace(t.Name)&&t.Name.Length<=120&&!string.IsNullOrWhiteSpace(t.Host)&&t.Host.Length<=253&&!t.Host.Any(char.IsWhiteSpace)&&(t.AuthType=="windows"||(t.AuthType=="sql"&&!string.IsNullOrWhiteSpace(t.Username)&&t.Username.Length<=128))&&t.Port>=1&&t.Port<=65535&&t.IntervalSeconds>=5&&t.IntervalSeconds<=300&&(t.AuthType=="sql"||t.AuthType=="windows");
 public record TestRequest(string Host,int Port,string Username,string? Password,bool Encrypt,bool TrustCertificate,Guid? ServerId,string AuthType="sql");
 static async Task<IResult> TestConnection(TestRequest target,NpgsqlDataSource db,CancellationToken ct) {
  if(string.IsNullOrWhiteSpace(target.Host)||target.Host.Length>253||target.Host.Any(char.IsWhiteSpace)||target.Port is <1 or >65535||(target.AuthType=="sql"&&string.IsNullOrWhiteSpace(target.Username)))return Results.BadRequest(new{code="invalid_configuration",message="Invalid hostname, port, or username"});
  if(target.AuthType=="windows")return Results.Ok(new {success=false,connected=false,stage="windows_service",code="requires_windows_service",message="Windows Authentication menggunakan identitas akun TriNetraCollector Windows Service. Simpan server lalu lihat status polling; backend Docker tidak dapat menguji kredensial Windows Service."});
  if(target.AuthType!="sql")return Results.BadRequest(new{code="invalid_configuration"});
  string? password=target.Password;
  if(string.IsNullOrEmpty(password)&&target.ServerId.HasValue){
   await using var pg=await db.OpenConnectionAsync(ct);
   await using var lookup=new NpgsqlCommand("SELECT password_cipher FROM monitored_servers WHERE id=@id",pg);
   lookup.Parameters.AddWithValue("id",target.ServerId.Value);
   var encrypted=await lookup.ExecuteScalarAsync(ct) as string;
   if(encrypted==null)return Results.NotFound(new{code="not_found"});
   password=Decrypt(encrypted);
  }
  if(string.IsNullOrEmpty(password))return Results.BadRequest(new{code="missing_password",message="Enter a password or select an existing server"});
  var connection=new SqlConnectionStringBuilder {
   DataSource=$"tcp:{target.Host},{target.Port}",InitialCatalog="master",
   UserID=target.Username,Password=password,Encrypt=target.Encrypt,TrustServerCertificate=target.TrustCertificate,
   ConnectTimeout=5,ApplicationName="TriNetra-ConnectionTest",Pooling=false
  };
  var timer=Stopwatch.StartNew();
  try {
   await using var sql=new SqlConnection(connection.ConnectionString);
   using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
   deadline.CancelAfter(TimeSpan.FromSeconds(12));
   await sql.OpenAsync(deadline.Token);timer.Stop();
   try {
    await using var cmd=new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id>50",sql){CommandTimeout=5};
    _=await cmd.ExecuteScalarAsync(deadline.Token);
   } catch(Exception ex)when(ex is SqlException or InvalidOperationException) {
    var code=SqlDiagnostics.Classify(ex);
    if(code=="collection_error" && ex is SqlException s && (s.Number==229||s.Number==297||s.Number==300))code="permission_denied";
    return Results.Ok(new{success=false,connected=true,stage="health_query",code,sqlErrorNumber=SqlDiagnostics.SqlErrorNumber(ex),message=SqlDiagnostics.Guidance(code),latencyMs=Math.Round(timer.Elapsed.TotalMilliseconds,1)});
   }
   return Results.Ok(new{success=true,connected=true,stage="completed",code="online",sqlErrorNumber=(int?)null,message="Connection and health query succeeded. SQL Agent access is checked separately by the collector.",latencyMs=Math.Round(timer.Elapsed.TotalMilliseconds,1)});
  } catch(Exception ex)when(ex is not OperationCanceledException || !ct.IsCancellationRequested){
   var code=SqlDiagnostics.Classify(ex);
   return Results.Ok(new{success=false,connected=false,stage="sql_connection",code,sqlErrorNumber=SqlDiagnostics.SqlErrorNumber(ex),message=SqlDiagnostics.Guidance(code)});
  }
 }
 public static void Map(WebApplication app) {
  app.MapPost("/api/servers/test",TestConnection);
  app.MapGet("/api/servers",async(NpgsqlDataSource db,CancellationToken ct)=>{
   var list=new List<object>();await using var c=await db.OpenConnectionAsync(ct);
   await using var cmd=new NpgsqlCommand(@"SELECT id,name,host,port,username,encrypt_connection,trust_certificate,enabled,interval_seconds,updated_at,auth_type FROM monitored_servers ORDER BY name",c);
   await using var r=await cmd.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct))list.Add(new{id=r.GetGuid(0),name=r.GetString(1),host=r.GetString(2),port=r.GetInt32(3),username=r.GetString(4),encrypt=r.GetBoolean(5),trustCertificate=r.GetBoolean(6),enabled=r.GetBoolean(7),intervalSeconds=r.GetInt32(8),updatedAt=r.GetDateTime(9),authType=r.GetString(10)});
   return Results.Ok(list);
  });
  app.MapPost("/api/servers",async(TargetRequest t,NpgsqlDataSource db,CancellationToken ct)=>{
   if(!Valid(t)||(t.AuthType=="sql"&&string.IsNullOrEmpty(t.Password)))return Results.BadRequest(new{error="Invalid target or missing password"});
   await using var c=await db.OpenConnectionAsync(ct);
   try{
    var id=Guid.NewGuid();
    await using var cmd=new NpgsqlCommand(@"INSERT INTO monitored_servers(id,name,host,port,username,password_cipher,encrypt_connection,trust_certificate,enabled,interval_seconds,auth_type)
     VALUES(@id,@n,@h,@p,@u,@pw,@e,@tc,@on,@i,@auth)",c);
    cmd.Parameters.AddWithValue("id",id);cmd.Parameters.AddWithValue("n",t.Name.Trim());cmd.Parameters.AddWithValue("h",t.Host.Trim());cmd.Parameters.AddWithValue("p",t.Port);cmd.Parameters.AddWithValue("u",t.Username);
    cmd.Parameters.AddWithValue("pw",t.AuthType=="sql"?Encrypt(t.Password!):"");cmd.Parameters.AddWithValue("auth",t.AuthType);cmd.Parameters.AddWithValue("e",t.Encrypt);cmd.Parameters.AddWithValue("tc",t.TrustCertificate);cmd.Parameters.AddWithValue("on",t.Enabled);cmd.Parameters.AddWithValue("i",t.IntervalSeconds);
    await cmd.ExecuteNonQueryAsync(ct);return Results.Created($"/api/servers/{id}",new{id});
   }catch(PostgresException e)when(e.SqlState=="23505"){return Results.Conflict(new{error="Name already exists"});}
  });
  app.MapPut("/api/servers/{id:guid}",async(Guid id,TargetRequest t,NpgsqlDataSource db,CancellationToken ct)=>{
   if(!Valid(t))return Results.BadRequest(new{error="Invalid server configuration"});
   await using var c=await db.OpenConnectionAsync(ct);
   try{
    await using(var previous=new NpgsqlCommand("SELECT auth_type,password_cipher FROM monitored_servers WHERE id=@id",c)){
     previous.Parameters.AddWithValue("id",id);
     await using var reader=await previous.ExecuteReaderAsync(ct);
     if(!await reader.ReadAsync(ct))return Results.NotFound();
     if(t.AuthType=="sql"&&string.IsNullOrEmpty(t.Password)&&(reader.GetString(0)!="sql"||string.IsNullOrEmpty(reader.GetString(1))))
      return Results.BadRequest(new{error="SQL password is required when switching from Windows Authentication"});
    }
    await using var cmd=new NpgsqlCommand(@"UPDATE monitored_servers SET name=@n,host=@h,port=@p,username=@u,encrypt_connection=@e,trust_certificate=@tc,enabled=@on,interval_seconds=@i,
     password_cipher=CASE WHEN @auth='windows' THEN '' ELSE COALESCE(@pw,password_cipher) END,auth_type=@auth,updated_at=now() WHERE id=@id",c);
    cmd.Parameters.AddWithValue("id",id);cmd.Parameters.AddWithValue("n",t.Name.Trim());cmd.Parameters.AddWithValue("h",t.Host.Trim());cmd.Parameters.AddWithValue("p",t.Port);cmd.Parameters.AddWithValue("u",t.Username);
    cmd.Parameters.AddWithValue("pw",NpgsqlDbType.Text,(object?)(string.IsNullOrEmpty(t.Password)||t.AuthType=="windows"?null:Encrypt(t.Password))??DBNull.Value);
    cmd.Parameters.AddWithValue("auth",t.AuthType);
    cmd.Parameters.AddWithValue("e",t.Encrypt);cmd.Parameters.AddWithValue("tc",t.TrustCertificate);cmd.Parameters.AddWithValue("on",t.Enabled);cmd.Parameters.AddWithValue("i",t.IntervalSeconds);
    return await cmd.ExecuteNonQueryAsync(ct)>0?Results.NoContent():Results.NotFound();
   }catch(PostgresException e)when(e.SqlState=="23505"){return Results.Conflict(new{error="Name already exists"});}
  });
  app.MapDelete("/api/servers/{id:guid}",async(Guid id,NpgsqlDataSource db,CancellationToken ct)=>{
   await using var c=await db.OpenConnectionAsync(ct);
   await using var cmd=new NpgsqlCommand("DELETE FROM monitored_servers WHERE id=@id",c);cmd.Parameters.AddWithValue("id",id);
   return await cmd.ExecuteNonQueryAsync(ct)>0?Results.NoContent():Results.NotFound();
  });
  app.MapGet("/api/server-health",async(NpgsqlDataSource db,CancellationToken ct)=>{
   var list=new List<object>();await using var c=await db.OpenConnectionAsync(ct);
   await using var cmd=new NpgsqlCommand(@"SELECT s.id,s.name,s.host,s.enabled,h.sampled_at,h.status,h.latency_ms,h.database_count,h.active_requests,h.blocked_requests,h.error_message
    FROM monitored_servers s LEFT JOIN LATERAL (SELECT * FROM health_samples h WHERE h.server_name=s.id::text ORDER BY sampled_at DESC LIMIT 1) h ON true ORDER BY s.name",c);
   await using var r=await cmd.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct)){var sample=r.IsDBNull(4)?(DateTime?)null:r.GetDateTime(4);
    var code=!r.GetBoolean(3)?"disabled":!sample.HasValue?"pending":DateTime.UtcNow-sample.Value>TimeSpan.FromMinutes(2)?"stale":r.GetString(5)=="online"?"online":r.GetString(5)=="offline"?"connection_failed":r.GetString(5);
    list.Add(new{id=r.GetGuid(0),name=r.GetString(1),host=r.GetString(2),enabled=r.GetBoolean(3),sampledAt=sample,status=code,
     connected=sample.HasValue&&DateTime.UtcNow-sample.Value<TimeSpan.FromMinutes(2)&&!r.IsDBNull(5)&&r.GetString(5)=="online",
     latencyMs=r.IsDBNull(6)?(double?)null:r.GetDouble(6),databaseCount=r.IsDBNull(7)?(int?)null:r.GetInt32(7),
     activeRequests=r.IsDBNull(8)?(int?)null:r.GetInt32(8),blockedRequests=r.IsDBNull(9)?(int?)null:r.GetInt32(9),error=code=="online"||code=="pending"||code=="disabled"?null:SqlDiagnostics.Guidance(code)});
   }return Results.Ok(list);
  });
 }
}
