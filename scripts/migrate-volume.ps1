param(
  [string]$SourceVolume = "mata-srikandhi_sentinel_pg",
  [string]$TargetVolume = "trinetra_sentinel_pg"
)
$ErrorActionPreference = "Stop"

function Assert-Docker([string]$Message) {
  if ($LASTEXITCODE -ne 0) { throw $Message }
}

if ($SourceVolume -eq $TargetVolume) { throw "Volume asal dan tujuan harus berbeda." }

docker info --format "{{.ServerVersion}}" | Out-Null
Assert-Docker "Docker daemon tidak dapat diakses."

# Query volume names instead of calling 'docker volume inspect' on a missing target.
# In Windows PowerShell 5.1 a native command's stderr can become a terminating
# error with ErrorActionPreference=Stop, even when the missing volume is expected.
$volumes = @(docker volume ls --format "{{.Name}}")
Assert-Docker "Tidak dapat membaca daftar Docker volume."

if ($SourceVolume -notin $volumes) {
  $available = if ($volumes.Count -gt 0) { $volumes -join ", " } else { "(tidak ada)" }
  throw "Volume asal '$SourceVolume' tidak ditemukan. Volume tersedia: $available. Gunakan -SourceVolume jika nama berbeda."
}
if ($TargetVolume -in $volumes) {
  throw "Volume tujuan '$TargetVolume' sudah ada. Migrasi dibatalkan agar data tidak tertimpa."
}

$active = @(docker ps -q --filter "volume=$SourceVolume")
Assert-Docker "Tidak dapat memeriksa container yang memakai volume asal."
if (($active -join "").Trim()) {
  throw "Masih ada container yang memakai volume asal. Hentikan PostgreSQL terlebih dahulu tanpa opsi -v."
}

# Inspect the source with a temporary read-only mount before making a destination.
docker run --rm --mount "type=volume,source=$SourceVolume,target=/from,readonly" busybox:1.36 sh -ec 'test -f /from/PG_VERSION'
Assert-Docker "Volume asal tidak berisi direktori data PostgreSQL (PG_VERSION tidak ditemukan). Tidak ada perubahan."

docker volume create $TargetVolume | Out-Null
Assert-Docker "Tidak dapat membuat volume tujuan."
$copy = 'set -e; cd /from; tar cf - . | tar xf - -C /to; test -f /to/PG_VERSION'
docker run --rm --mount "type=volume,source=$SourceVolume,target=/from,readonly" --mount "type=volume,source=$TargetVolume,target=/to" busybox:1.36 sh -ec $copy
Assert-Docker "Gagal menyalin data. Volume asal tetap utuh. Volume tujuan mungkin parsial; periksa sebelum mencoba ulang."

Write-Host "Migrasi selesai: $SourceVolume -> $TargetVolume"
Write-Host "Volume lama sengaja tidak dihapus. Jalankan TriNetra dan verifikasi histori sebelum pembersihan."
