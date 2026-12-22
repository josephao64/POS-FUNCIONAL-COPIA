# Deploy manual de rest.sistemi.com.gt desde Windows (PowerShell), para cuando GitHub Actions no puede correr.
# Hace lo mismo que el job "deploy" de .github/workflows/deploy-rest.yml: construye la imagen, la sube con
# el esquema y las migraciones, ejecuta deploy/rest/deploy.sh en el servidor y comprueba /health.
# No toca SUPERADMIN_BOOTSTRAP_TOKEN: se conserva el valor que ya tenga /home/deploy/rest/.env.
# Requisitos: Docker Desktop y la llave SSH del usuario deploy cargada en el agente SSH de Windows.
# Uso, desde la raíz del repositorio:  powershell -ExecutionPolicy Bypass -File deploy/rest/deploy-manual.ps1
param(
    [string]$Target = "deploy@159.223.172.62",
    [string]$Url = "https://rest.sistemi.com.gt/health"
)
$ErrorActionPreference = "Stop"
# Sin preguntas interactivas: si la llave no está en el agente o el servidor no responde, falla con un error en lugar de quedarse colgado.
$SshOpts = @("-o", "BatchMode=yes", "-o", "ConnectTimeout=15", "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=4")
Set-Location (git rev-parse --show-toplevel)

function Run([string]$exe, [string[]]$argv) {
    & $exe @argv
    if ($LASTEXITCODE -ne 0) { throw "$exe falló (código $LASTEXITCODE)" }
}

$version = (git rev-parse HEAD).Trim()
if (git status --porcelain) { throw "Confirma los cambios antes de etiquetar el despliegue con el SHA del commit." }
$image = "control-operativo-web:$version"
Write-Host "==> Construyendo imagen $image"
Run docker @("build", "-f", "backend-dotnet/Dockerfile", "--build-arg", "APP_VERSION=$version", "-t", $image, ".")

$tmp = Join-Path $env:TEMP "rest-image"
New-Item -ItemType Directory -Force $tmp | Out-Null
$tar = Join-Path $tmp "image.tar"
$gz = Join-Path $tmp "image.tar.gz"
Write-Host "==> Exportando y comprimiendo la imagen"
Run docker @("save", "-o", $tar, $image)
$in = [IO.File]::OpenRead($tar)
$out = [IO.File]::Create($gz)
$zip = New-Object IO.Compression.GZipStream($out, [IO.Compression.CompressionLevel]::Optimal)
$in.CopyTo($zip); $zip.Dispose(); $out.Dispose(); $in.Dispose()
Remove-Item $tar

Write-Host "==> Subiendo imagen y archivos a $Target"
Run ssh (@($SshOpts) + @("-n", $Target, "mkdir -p /home/deploy/rest/migrations"))
Run scp (@($SshOpts) + @($gz, "${Target}:/home/deploy/rest/image.tar.gz"))
Run scp (@($SshOpts) + @("deploy/rest/docker-compose.yml", "deploy/rest/deploy.sh", "deploy/rest/backup-db.sh",
          "backend-dotnet/scripts/migrate-db.sh", "backend/db/schema.sql", "${Target}:/home/deploy/rest/"))
$migrations = Get-ChildItem backend/db/migrations -Filter *.sql | ForEach-Object { $_.FullName }
Run scp (@($SshOpts) + @($migrations) + "${Target}:/home/deploy/rest/migrations/")
Remove-Item $gz

Write-Host "==> Desplegando en el servidor (respaldo, migraciones, reinicio)"
Run ssh (@($SshOpts) + @("-n", $Target, "bash /home/deploy/rest/deploy.sh $version"))

Write-Host "==> Verificando $Url"
for ($i = 0; $i -lt 12; $i++) {
    try { $r = Invoke-WebRequest -UseBasicParsing -TimeoutSec 10 $Url; if ($r.StatusCode -eq 200) { Write-Host "OK: $($r.Content)"; exit 0 } } catch {}
    Start-Sleep 5
}
throw "El healthcheck público falló"
