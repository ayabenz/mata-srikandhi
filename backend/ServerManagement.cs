using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

public static class ServerManagement {
 public record TargetRequest(string Name,string Host,int Port,string Username,string? Password,bool Encrypt,bool TrustCertificate,bool Enabled,int IntervalSeconds);
 public static async Task Init(NpgsqlDataSource db) {
  await using var c=await db.OpenConnectionAsync();
  await using var cmd=new NpgsqlCommand(@"CREATE TABLE IF NOT EXISTS monitored_servers (
    id UUID PRIMARY KEY, name TEXT NOT NULL UNIQUE, host TEXT NOT NULL, port INTEGER NOT NULL,
    username TEXT NOT NULL, password_cipher TEXT NOT NULL, encrypt_connection BOOLEAN NOT NULL DEFAULT true,
    trust_certificate BOOLEAN NOT NULL DEFAULT false, enabled BOOLEAN NOT NULL DEFAULT true,
    interval_seconds INTEGER NOT NULL DEFAULT 10, updated_at TIMESTAMPTZ NOT NULL DEFAULT now()
  )",c);
  await cmd.ExecuteNonQueryAsync();
 }
 static byte[] Key() {
  var raw=Environment.GetEnvironmentVariable("MONITOR_ENCRYPTION_KEY") ?? throw new InvalidOperationException("MONITOR_ENCRYPTION_KEY is required");
  var key=Convert.FromBase64String(raw);
  if(key.Length!=32)throw new InvalidOperationException("MONITOR_ENCRYPTION_KEY must contain 32 bytes");
  return key;
 }
 static string Encrypt(string plain) {
  var nonce=RandomNumberGenerator.GetBytes(12);var data=System.Text.Encoding.UTF8.GetBytes(plain);
  var cipher=new byte[data.Length];var tag=new byte[16];
  using(var aes=new AesGcm(Key(),16))aes.Encrypt(nonce,data,cipher,tag);
  return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
 }
 static bool Valid(TargetRequest t)=>!string.IsNullOrWhiteSpace(t.Name)&&t.Name.Length<=120&&!string.IsNullOrWhiteSpace(t.Host)&&t.Host.Length<=253&&!t.Host.Any(char.IsWhiteSpace)&&!string.IsNullOrWhiteSpace(t.Username)&&t.Username.Length<=128&&t.Port>=1&&t.Port<=65535&&t.IntervalSeconds>=5&&t.IntervalSeconds<=300;
 public static void Map(WebApplication app) {
  app.MapGet("/api/servers",async(NpgsqlDataSource db,CancellationToken ct)=>{
   var list=new List<object>();await using var c=await db.OpenConnectionAsync(ct);
   await using var cmd=new NpgsqlCommand(@"SELECT id,name,host,port,username,encrypt_connection,trust_certificate,enabled,interval_seconds,updated_at FROM monitored_servers ORDER BY name",c);
   await using var r=await cmd.ExecuteReaderAsync(ct);
   while(await r.ReadAsync(ct))list.Add(new{id=r.GetGuid(0),name=r.GetString(1),host=r.GetString(2),port=r.GetInt32(3),username=r.GetString(4),encrypt=r.GetBoolean(5),trustCertificate=r.GetBoolean(6),enabled=r.GetBoolean(7),intervalSeconds=r.GetInt32(8),updatedAt=r.GetDateTime(9)});
   return Results.Ok(list);
  });
  app.MapPost("/api/servers",async(TargetRequest t,NpgsqlDataSource db,CancellationToken ct)=>{
   if(!Valid(t)||string.IsNullOrEmpty(t.Password))return Results.BadRequest(new{error="Invalid target or missing password"});
   await using var c=await db.OpenConnectionAsync(ct);
   try{
    var id=Guid.NewGuid();
    await using var cmd=new NpgsqlCommand(@"INSERT INTO monitored_servers(id,name,host,port,username,password_cipher,encrypt_connection,trust_certificate,enabled,interval_seconds)
     VALUES(@id,@n,@h,@p,@u,@pw,@e,@tc,@on,@i)",c);
    cmd.Parameters.AddWithValue("id",id);cmd.Parameters.AddWithValue("n",t.Name.Trim());cmd.Parameters.AddWithValue("h",t.Host.Trim());cmd.Parameters.AddWithValue("p",t.Port);cmd.Parameters.AddWithValue("u",t.Username);
    cmd.Parameters.AddWithValue("pw",Encrypt(t.Password));cmd.Parameters.AddWithValue("e",t.Encrypt);cmd.Parameters.AddWithValue("tc",t.TrustCertificate);cmd.Parameters.AddWithValue("on",t.Enabled);cmd.Parameters.AddWithValue("i",t.IntervalSeconds);
    await cmd.ExecuteNonQueryAsync(ct);return Results.Created($"/api/servers/{id}",new{id});
   }catch(PostgresException e)when(e.SqlState=="23505"){return Results.Conflict(new{error="Name already exists"});}
  });
  app.MapPut("/api/servers/{id:guid}",async(Guid id,TargetRequest t,NpgsqlDataSource db,CancellationToken ct)=>{
   if(!Valid(t))return Results.BadRequest(new{error="Invalid server configuration"});
   await using var c=await db.OpenConnectionAsync(ct);
   try{
    await using var cmd=new NpgsqlCommand(@"UPDATE monitored_servers SET name=@n,host=@h,port=@p,username=@u,encrypt_connection=@e,trust_certificate=@tc,enabled=@on,interval_seconds=@i,
     password_cipher=COALESCE(@pw,password_cipher),updated_at=now() WHERE id=@id",c);
    cmd.Parameters.AddWithValue("id",id);cmd.Parameters.AddWithValue("n",t.Name.Trim());cmd.Parameters.AddWithValue("h",t.Host.Trim());cmd.Parameters.AddWithValue("p",t.Port);cmd.Parameters.AddWithValue("u",t.Username);
    cmd.Parameters.AddWithValue("pw",NpgsqlDbType.Text,(object?)(string.IsNullOrEmpty(t.Password)?null:Encrypt(t.Password))??DBNull.Value);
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
    list.Add(new{id=r.GetGuid(0),name=r.GetString(1),host=r.GetString(2),enabled=r.GetBoolean(3),sampledAt=sample,status=r.IsDBNull(5)?"pending":r.GetString(5),
     connected=sample.HasValue&&DateTime.UtcNow-sample.Value<TimeSpan.FromMinutes(2)&&!r.IsDBNull(5)&&r.GetString(5)=="online",
     latencyMs=r.IsDBNull(6)?(double?)null:r.GetDouble(6),databaseCount=r.IsDBNull(7)?(int?)null:r.GetInt32(7),
     activeRequests=r.IsDBNull(8)?(int?)null:r.GetInt32(8),blockedRequests=r.IsDBNull(9)?(int?)null:r.GetInt32(9),error=r.IsDBNull(10)?null:r.GetString(10)});
   }return Results.Ok(list);
  });
 }
}
