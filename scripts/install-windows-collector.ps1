param(
  [Parameter(Mandatory=$true)][string]$PublishDirectory,
  [string]$ServiceAccount = "",
  [string]$ProjectEnv = ".env",
  [string]$ServiceName = "TriNetraCollector"
)
$ErrorActionPreference = "Stop"
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "Run PowerShell as Administrator." }
$existing=Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if($existing){
 $info=Get-CimInstance Win32_Service -Filter "Name='$ServiceName'"
 $expected=Join-Path $env:ProgramData "TriNetra\Collector\Collector.exe"
 if(-not $info -or $info.PathName -notlike "*$expected*"){throw "Service lain menggunakan nama $ServiceName"}
 if($existing.Status -ne 'Stopped'){Stop-Service $ServiceName; $existing.WaitForStatus('Stopped',[TimeSpan]::FromSeconds(30))}
 if(-not $ServiceAccount){$ServiceAccount=$info.StartName}
}else{
 if(-not $ServiceAccount){$ServiceAccount=Read-Host 'Windows Service account (DOMAIN\svc_trinetra)'}
 if(-not $ServiceAccount){throw 'ServiceAccount diperlukan'}
}
$exe = Join-Path (Resolve-Path $PublishDirectory) "Collector.exe"
if (-not (Test-Path $exe)) { throw "Collector.exe not found in $PublishDirectory. Download and extract the Windows artifact first." }
if (-not (Test-Path $ProjectEnv)) { throw "Missing $ProjectEnv. Use existing project .env containing the original keys." }
$entries = @{}
Get-Content $ProjectEnv | ForEach-Object {
  if ($_ -match '^\s*([A-Za-z_][A-Za-z0-9_]*)=(.*)) {
    $entries[$matches[1]]=$matches[2].Trim().Trim('"')
  }
}
if (-not $entries['POSTGRES_PASSWORD'] -or -not $entries['MONITOR_ENCRYPTION_KEY']) { throw "POSTGRES_PASSWORD / MONITOR_ENCRYPTION_KEY missing in $ProjectEnv." }
$target = Join-Path $env:ProgramData "TriNetra\\Collector"
New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item -Path (Join-Path (Resolve-Path $PublishDirectory) '*') -Destination $target -Recurse -Force
$config = @{
  ConnectionStrings = @{ Monitoring = "Host=127.0.0.1;Port=15432;Database=sentinel;Username=sentinel;Password=$($entries['POSTGRES_PASSWORD'])" }
  MONITOR_ENCRYPTION_KEY = $entries['MONITOR_ENCRYPTION_KEY']
} | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText((Join-Path $target 'appsettings.json'),$config,[System.Text.UTF8Encoding]::new($false))
icacls.exe $target /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' "${ServiceAccount}:(OI)(CI)RX" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to secure collector directory ACL. Service was not installed." }
if(-not $existing){
 $cred=Get-Credential -UserName $ServiceAccount -Message 'Password Windows Service account'
 New-Service -Name $ServiceName -DisplayName "TriNetra Collector" -Description "Read-only SQL Server health and Agent monitoring" -BinaryPathName ('"' + (Join-Path $target 'Collector.exe') + '"') -StartupType Automatic -Credential $cred | Out-Null
}
Start-Service $ServiceName
Write-Host "TriNetra Windows Service installed. Inspect: Get-Service $ServiceName"
) {
    $entries[$matches[1]]=$matches[2].Trim().Trim('"')
  }
}
if (-not $entries['POSTGRES_PASSWORD'] -or -not $entries['MONITOR_ENCRYPTION_KEY']) { throw "POSTGRES_PASSWORD / MONITOR_ENCRYPTION_KEY missing in $ProjectEnv." }
$target = Join-Path $env:ProgramData "TriNetra\\Collector"
New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item -Path (Join-Path (Resolve-Path $PublishDirectory) '*') -Destination $target -Recurse -Force
$config = @{
  ConnectionStrings = @{ Monitoring = "Host=127.0.0.1;Port=15432;Database=sentinel;Username=sentinel;Password=$($entries['POSTGRES_PASSWORD'])" }
  MONITOR_ENCRYPTION_KEY = $entries['MONITOR_ENCRYPTION_KEY']
} | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText((Join-Path $target 'appsettings.json'),$config,[System.Text.UTF8Encoding]::new($false))
icacls.exe $target /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' "${ServiceAccount}:(OI)(CI)RX" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to secure collector directory ACL. Service was not installed." }
$cred = Get-Credential -UserName $ServiceAccount -Message "Windows credential for TriNetraCollector service"
New-Service -Name $ServiceName -DisplayName "TriNetra Collector" -Description "Read-only SQL Server health and Agent monitoring" -BinaryPathName ('"' + (Join-Path $target 'Collector.exe') + '"') -StartupType Automatic -Credential $cred | Out-Null
Start-Service $ServiceName
Write-Host "TriNetra Windows Service installed. Inspect: Get-Service $ServiceName"
