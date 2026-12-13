$ErrorActionPreference = "Stop"

$projectDir = Join-Path $PSScriptRoot "src\SuporteInfocenter"
$projectFile = Join-Path $projectDir "SuporteInfocenter.csproj"
$releaseExe = Join-Path $projectDir "bin\Release\SuporteInfocenter.exe"
$outputBin = Join-Path $PSScriptRoot "bin\SuporteInfocenter.exe"
$distExe = "D:\projetos antigravity\exe atualizador up\SuporteInfocenter.exe"

Write-Host "Compilando SuporteInfocenter (WPF / .NET Framework 4.8) em modo Release..." -ForegroundColor Cyan
dotnet build $projectFile -c Release --nologo

if ($LASTEXITCODE -eq 0 -and (Test-Path $releaseExe)) {
    if (-not (Test-Path (Split-Path $outputBin))) {
        New-Item -ItemType Directory -Path (Split-Path $outputBin) -Force | Out-Null
    }
    Copy-Item $releaseExe $outputBin -Force
    Write-Host "Compilado com sucesso: $outputBin" -ForegroundColor Green

    if (Test-Path (Split-Path $distExe)) {
        Copy-Item $releaseExe $distExe -Force
        Write-Host "Copiado para distribuicao: $distExe" -ForegroundColor Green
    }

    $sizeKB = [Math]::Round((Get-Item $outputBin).Length / 1KB, 1)
    Write-Host "Tamanho do executavel: $sizeKB KB" -ForegroundColor Yellow
} else {
    Write-Host "Erro na compilacao." -ForegroundColor Red
    exit 1
}