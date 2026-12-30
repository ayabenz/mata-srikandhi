[CmdletBinding()]
param([string]$ServiceAccount="",[string]$Repository="ayabenz/trinetra",[switch]$SkipGitPull,[switch]$ResumedAfterPull)
$ErrorActionPreference="Stop"
Set-StrictMode -Version Latest
$root=(Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $root
function Check([string]$reason){if($LASTEXITCODE -ne 0){throw $reason}}
function Step([string]$message){Write-Host "";Write-Host ("=== "+$message+" ===") -ForegroundColor Cyan}
function GetGh {
 $g=Get-Command gh -ErrorAction SilentlyContinue
 if($g){return $g.Source}
 foreach($p in @("$env:ProgramFiles\GitHub CLI\gh.exe","$env:LOCALAPPDATA\Programs\GitHub CLI\gh.exe")){if(Test-Path $p){return $p}}
 return $null
}
if(-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw "Buka PowerShell as Administrator"}
if(-not (Test-Path ".env")){throw ".env tidak ditemukan. Jangan buat ulang kunci enkripsi atau password database."}
Step "Update repository"
if(-not $SkipGitPull){
 $shaBefore=(git rev-parse HEAD).Trim()
 Check "Tidak dapat membaca HEAD sebelum git pull"
 git pull --ff-only origin main
 Check "Git pull gagal; setup dibatalkan"
 $shaAfter=(git rev-parse HEAD).Trim()
 Check "Tidak dapat membaca HEAD setelah git pull"
 if($shaAfter -ne $shaBefore){
  if($ResumedAfterPull){throw "Pengaman restart: setup sudah pernah dijalankan ulang; tidak akan mengulangi restart."}
  Step "Mulai ulang dengan setup-windows.ps1 versi hasil git pull"
  # The currently running script was parsed before git pull; run the refreshed file
  # in a new PowerShell process so updated functions and logic are actually loaded.
  $updatedScript=Join-Path $PSScriptRoot "setup-windows.ps1"
  $powershellExe=Join-Path $PSHOME "powershell.exe"
  if(-not (Test-Path -LiteralPath $powershellExe)){$powershellExe=(Get-Process -Id $PID).Path}
  $relaunchArgs=@("-NoProfile","-ExecutionPolicy","Bypass","-File",$updatedScript,"-SkipGitPull","-ResumedAfterPull","-Repository",$Repository)
  if($ServiceAccount){$relaunchArgs+=@("-ServiceAccount",$ServiceAccount)}
  & $powershellExe @relaunchArgs
  $childExit=$LASTEXITCODE
  if($childExit -ne 0){throw "Setup versi terbaru gagal dengan exit code $childExit"}
  exit 0
 }
}
Step "Periksa Docker dan GitHub CLI"
docker info --format "{{.ServerVersion}}" | Out-Null
Check "Docker Desktop tidak berjalan"
$gh=GetGh
if(-not $gh){
 if(-not (Get-Command winget -ErrorAction SilentlyContinue)){throw "gh CLI dan winget tidak tersedia. Instal GitHub CLI lebih dahulu."}
 winget install --id GitHub.cli --exact --source winget --accept-package-agreements --accept-source-agreements
 Check "Instalasi GitHub CLI gagal"
 $gh=GetGh
 if(-not $gh){throw "Buka PowerShell baru agar gh.exe terdeteksi lalu ulangi setup"}
}
$previousErrorAction=$ErrorActionPreference
$ErrorActionPreference="Continue"
try{& $gh auth status --hostname github.com 2>$null | Out-Null;$authCode=$LASTEXITCODE}finally{$ErrorActionPreference=$previousErrorAction}
if($authCode -ne 0){
 Write-Host "Otorisasi GitHub via browser (satu kali)"
 & $gh auth login --hostname github.com --git-protocol https --web
 Check "Login GitHub CLI gagal"
}
Step "Temukan workflow sukses untuk commit ini"
$sha=(git rev-parse HEAD).Trim();Check "Gagal mendapatkan commit"
$json=& $gh run list --repo $Repository --workflow build-images.yml --branch main --limit 40 --json databaseId,headSha,conclusion
Check "Gagal membaca daftar GitHub Actions"
# ConvertFrom-Json on Windows PowerShell 5.1 can return the JSON array as
# one pipeline object. Iterate individual runs explicitly, never a nested array.
$runList=ConvertFrom-Json -InputObject ($json -join "`n")
$selectedRun=$null
foreach($candidate in $runList){
 if([string]$candidate.headSha -ceq $sha -and [string]$candidate.conclusion -eq "success"){
  $selectedRun=$candidate
  break
 }
}
if($null -eq $selectedRun){throw "Build main commit $sha belum sukses. Cek https://github.com/$Repository/actions; jalankan lagi setelah workflow sukses."}
$runId=[long]$selectedRun.databaseId
if($runId -le 0){throw "ID workflow tidak valid: $runId"}
Write-Host "Build terpilih: $runId ($sha)"
Step "Unduh Windows Collector otomatis"
$out=Join-Path $root ".trinetra-download"
if(Test-Path $out){Remove-Item -LiteralPath $out -Recurse -Force}
New-Item -ItemType Directory -Path $out -Force | Out-Null
& $gh run download $runId --repo $Repository --name "trinetra-windows-collector-$sha" --dir $out
Check "Download artifact gagal"
if(-not (Test-Path (Join-Path $out "Collector.exe"))){throw "Artifact tidak berisi Collector.exe"}
Step "Hentikan collector Docker lama"
docker compose -f compose.yaml -f compose.ghcr.yaml stop collector
Check "Gagal menghentikan Docker collector"
docker compose -f compose.yaml -f compose.ghcr.yaml rm -sf collector
Check "Gagal menghapus Docker collector"
Step "Pull Docker images versi commit yang sama"
$env:IMAGE_TAG="sha-$sha"
$compose=@("-f","compose.yaml","-f","compose.ghcr.yaml","-f","compose.windows-service.yaml")
docker compose @compose pull
Check "Docker pull gagal"
docker compose @compose up -d --no-build
Check "Docker Compose up gagal"
Step "Verifikasi Docker backend dan PostgreSQL"
$health=Invoke-RestMethod -Uri "http://127.0.0.1:8080/api/health" -TimeoutSec 15
if($health.status -ne "up"){throw "Backend TriNetra belum siap"}
docker compose @compose exec -T postgres pg_isready -U sentinel -d sentinel
Check "PostgreSQL belum sehat"
Step "Pasang / upgrade Windows Service"
$params=@{PublishDirectory=$out;ProjectEnv=(Join-Path $root ".env")}
if($ServiceAccount){$params.ServiceAccount=$ServiceAccount}
& (Join-Path $PSScriptRoot "install-windows-collector.ps1") @params
if(-not $?){throw "Instalasi Windows Service gagal"}
Step "Selesai"
docker compose @compose ps
Get-Service TriNetraCollector | Format-Table Name,Status,StartType
Write-Host "Dashboard: http://localhost:8080"
