using Microsoft.Data.SqlClient;
using System.Security.Authentication;
using System.Net.Sockets;

public static class SqlDiagnostics {
 public static string Classify(Exception e) {
  for(Exception? current=e;current!=null;current=current.InnerException) {
   if(current is AuthenticationException) return "tls_error";
   if(current is SqlException sql) {
    if(sql.Number==18456||sql.Number==18452||sql.Number==18470||sql.Number==18487||sql.Number==18488) return "authentication_failed";
    if(sql.Number==229||sql.Number==297||sql.Number==300||sql.Number==262||sql.Number==916) return "permission_denied";
    if(sql.Number==-2146893019||sql.Number==-2146762487||sql.Number==-2146893022) return "tls_error";
    if(sql.Number==53||sql.Number==26||sql.Number==40||sql.Number==2||sql.Number==-2||sql.Number==10060||sql.Number==10061) return "connection_failed";
    return "collection_error";
   }
   if(current is SocketException||current is TimeoutException) return "connection_failed";
  }
  return "collection_error";
 }
 public static int? SqlErrorNumber(Exception exception) {
  for(Exception? current=exception;current!=null;current=current.InnerException) {
   if(current is SqlException sql)return sql.Number;
  }
  return null;
 }
 public static string Guidance(string code)=>code switch {
  "authentication_failed"=>"Check SQL login and password.",
  "permission_denied"=>"Check VIEW SERVER STATE and SQL Agent read permissions.",
  "tls_error"=>"Check server certificate trust and encryption settings.",
  "connection_failed"=>"Check host, TCP port, firewall, and SQL Server availability.",
  _=>"Review collector diagnostics and SQL permissions."
 };
}
