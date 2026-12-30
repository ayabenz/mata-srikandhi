param(
 [Parameter(Mandatory=$true)][string]$PublishDirectory,
 [string]$ServiceAccount="LocalSystem",
 [string]$ProjectEnv=".env",
 [string]$ServiceName="TriNetraCollector"
)
$ErrorActionPreference="Stop"
function Check([string]$s){if($LASTEXITCODE -ne 0){throw $s}}
if(-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw "Administrator PowerShell diperlukan"}
$src=(Resolve-Path $PublishDirectory).Path
if(-not (Test-Path (Join-Path $src "Collector.exe"))){throw "Collector.exe tidak ditemukan"}
if(-not (Test-Path $ProjectEnv)){throw "File .env tidak ditemukan"}
$vars=@{}
Get-Content $ProjectEnv | ForEach-Object {if($_ -match '^\s*([A-Za-z_][A-Za-z0-9_]*)=(.*)$'){$vars[$Matches[1]]=$Matches[2].Trim().Trim('"').Trim("'")}}
if(-not $vars["POSTGRES_PASSWORD"] -or -not $vars["MONITOR_ENCRYPTION_KEY"]){throw "Kredensial PostgreSQL atau encryption key tidak ada di .env"}
if(([Convert]::FromBase64String($vars["MONITOR_ENCRYPTION_KEY"])).Length -ne 32){throw "Encryption key bukan 32 bytes"}
$target=Join-Path $env:ProgramData "TriNetra\Collector"
$exe=Join-Path $target "Collector.exe"
$existing=Get-Service $ServiceName -ErrorAction SilentlyContinue
if($existing){
 $serviceInfo=Get-CimInstance Win32_Service -Filter "Name='$ServiceName'"
 if(-not $serviceInfo -or $serviceInfo.PathName -notlike "*$exe*"){throw "Service dengan nama sama sudah menggunakan executable lain"}
 $isLocalSystem=$ServiceAccount -in @("LocalSystem","NT AUTHORITY\\SYSTEM")
 $isCurrentLocalSystem=$serviceInfo.StartName -in @("LocalSystem","NT AUTHORITY\\SYSTEM")
 if(($isLocalSystem -and -not $isCurrentLocalSystem) -or (-not $isLocalSystem -and $ServiceAccount -ne $serviceInfo.StartName)){
  throw "Service sudah memakai akun $($serviceInfo.StartName), berbeda dengan $ServiceAccount. Ubah secara eksplisit melalui Services.msc sebelum update."
 }
 $ServiceAccount=$serviceInfo.StartName
 if($existing.Status -ne "Stopped"){Stop-Service $ServiceName; $existing.WaitForStatus("Stopped",[TimeSpan]::FromSeconds(30))}
}else{
 if(-not $ServiceAccount){$ServiceAccount="LocalSystem"}
}
New-Item -ItemType Directory -Path $target -Force | Out-Null
Copy-Item -Path (Join-Path $src "*") -Destination $target -Recurse -Force
$json=@{ConnectionStrings=@{Monitoring="Host=127.0.0.1;Port=15432;Database=sentinel;Username=sentinel;Password=$($vars["POSTGRES_PASSWORD"])" };MONITOR_ENCRYPTION_KEY=$vars["MONITOR_ENCRYPTION_KEY"]} | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText((Join-Path $target "appsettings.json"),$json,(New-Object System.Text.UTF8Encoding($false)))
$isLocalSystem=$ServiceAccount -in @("LocalSystem","NT AUTHORITY\\SYSTEM")
$aclArgs=@("/inheritance:r","/grant:r","*S-1-5-18:(OI)(CI)F","*S-1-5-32-544:(OI)(CI)F")
if(-not $isLocalSystem){$aclArgs+=("$($ServiceAccount):(OI)(CI)RX")}
& icacls.exe $target @aclArgs | Out-Null
Check "Gagal mengatur ACL Windows Service"
if(-not $existing){
 $baseArgs=@{Name=$ServiceName;DisplayName="TriNetra Collector";Description="SQL Server monitoring";BinaryPathName=('"' + $exe + '"');StartupType="Automatic"}
 if($isLocalSystem){
  # New-Service without Credential installs as LocalSystem. No password prompt.
  New-Service @baseArgs | Out-Null
 }else{
  $creds=Get-Credential -UserName $ServiceAccount -Message "Password akun Windows Service"
  if(-not $creds){throw "Credential wajib diisi"}
  New-Service @baseArgs -Credential $creds | Out-Null
 }
}
Start-Service $ServiceName
(Get-Service $ServiceName).WaitForStatus("Running",[TimeSpan]::FromSeconds(30))
Write-Host "TriNetraCollector Running"
