[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dotnetDir = Join-Path $repoRoot 'backend-dotnet'
$checksProject = Join-Path $dotnetDir 'ControlOperativo.Checks'
$results = [System.Collections.Generic.List[object]]::new()

function Invoke-QaStep {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$WorkingDirectory,
        [Parameter(Mandatory)][string]$Command,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    Write-Host "`n=== $Name ===" -ForegroundColor Cyan
    Push-Location $WorkingDirectory
    try {
        & $Command @Arguments
        $exitCode = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($exitCode -ne 0) {
        $results.Add([pscustomobject]@{ Prueba = $Name; Resultado = 'FALLÓ'; Codigo = $exitCode })
        throw "La prueba '$Name' terminó con código $exitCode."
    }

    $results.Add([pscustomobject]@{ Prueba = $Name; Resultado = 'APROBÓ'; Codigo = 0 })
}

try {
    Invoke-QaStep -Name 'Restaurar solución .NET' -WorkingDirectory $dotnetDir `
        -Command 'dotnet' -Arguments @('restore', 'ControlOperativo.sln')
    Invoke-QaStep -Name 'Compilar .NET Release' -WorkingDirectory $dotnetDir `
        -Command 'dotnet' -Arguments @('build', 'ControlOperativo.sln', '--configuration', 'Release', '--no-restore')
    Invoke-QaStep -Name 'Checks funcionales .NET sin base de datos' -WorkingDirectory $repoRoot `
        -Command 'dotnet' -Arguments @('run', '--project', $checksProject, '--configuration', 'Release', '--no-build')
    Invoke-QaStep -Name 'Pruebas unitarias de recordatorios Node' -WorkingDirectory (Join-Path $repoRoot 'backend') `
        -Command 'node' -Arguments @('--test', 'scripts/agenda-reminders.test.js')

    Write-Host "`n=== Resumen QA ===" -ForegroundColor Cyan
    $results | Format-Table -AutoSize
    Write-Host 'Suite local QA aprobada.' -ForegroundColor Green
}
catch {
    Write-Host "`nEjecución detenida: $_" -ForegroundColor Red
    if ($results.Count -gt 0) { $results | Format-Table -AutoSize }
    exit 1
}
