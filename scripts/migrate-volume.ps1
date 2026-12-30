param(
  [string]$SourceVolume = "mata-srikandhi_sentinel_pg",
  [string]$TargetVolume = "trinetra_sentinel_pg"
)
$ErrorActionPreference = "Stop"
function Assert-Docker($Message) {
  if ($LASTEXITCODE -ne 0) { throw $Message }
}
if ($SourceVolume -eq $TargetVolume) { throw "Volume asal dan tujuan harus berbeda." }
docker info --format "{{.ServerVersion}}" | Out-Null
Assert-Docker "Docker daemon tidak dapat diakses."
docker volume inspect $SourceVolume *> $null
Assert-Docker "Volume asal '$SourceVolume' tidak ditemukan. Periksa dengan docker volume ls."
docker volume inspect $TargetVolume *> $null
if ($LASTEXITCODE -eq 0) { throw "Volume tujuan '$TargetVolume' sudah ada. Migrasi dibatalkan agar data tidak tertimpa." }
$active = @(docker ps -q --filter "volume=$SourceVolume")
Assert-Docker "Tidak dapat memeriksa container yang memakai volume asal."
if ($active.Count -gt 0 -and ($active -join "").Trim()) { throw "Masih ada container yang memakai volume asal. Hentikan terlebih dahulu tanpa opsi -v." }
docker volume create $TargetVolume | Out-Null
Assert-Docker "Tidak dapat membuat volume tujuan."
$cmd = 'test -f /from/PG_VERSION && test ! -e /to/PG_VERSION && cd /from && tar cf - . | tar xf - -C /to && test -f /to/PG_VERSION'
docker run --rm --mount "type=volume,source=$SourceVolume,target=/from,readonly" --mount "type=volume,source=$TargetVolume,target=/to" busybox:1.36 sh -ec $cmd
Assert-Docker "Gagal menyalin data. Volume asal tetap utuh; periksa volume tujuan sebelum mencoba ulang."
Write-Host "Migrasi selesai: $SourceVolume -> $TargetVolume"
Write-Host "Volume lama sengaja tidak dihapus. Jalankan TriNetra dan verifikasi histori sebelum pembersihan."
