$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Push-Location $projectRoot
try {
    $distDir = Join-Path $projectRoot 'dist'
    $pubDir = Join-Path $distDir 'publish\win-x64'
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null
    if (Test-Path $pubDir) { Remove-Item $pubDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pubDir | Out-Null

    Write-Host '=== Running .NET & Go test suites ==='
    & dotnet test desktop\RuneterraVault.sln
    if ($LASTEXITCODE -ne 0) { throw 'Desktop integration tests failed' }

    Push-Location server
    try {
        & go test -count=1 ./...
        if ($LASTEXITCODE -ne 0) { throw 'Go server tests failed' }
    } finally { Pop-Location }

    Write-Host '=== Publishing Windows x64 self-contained desktop ==='
    & dotnet publish desktop\src\RuneterraVault.App\RuneterraVault.App.csproj `
        -c Release -r win-x64 --self-contained true `
        -p:PublishReadyToRun=true -p:DebugType=None -p:DebugSymbols=false `
        -o $pubDir
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

    # Ensure whisper_worker.py is placed under tools\ in publish directory
    $toolsPub = Join-Path $pubDir 'tools'
    New-Item -ItemType Directory -Force -Path $toolsPub | Out-Null
    Copy-Item (Join-Path $projectRoot 'desktop\tools\whisper_worker.py') (Join-Path $toolsPub 'whisper_worker.py') -Force

    Write-Host '=== Building portable win-x64 ZIP ==='
    $portableZip = Join-Path $distDir 'RuneterraVault-win-x64-1.0.0.zip'
    if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
    $stagePortable = Join-Path $distDir 'portable-stage\RuneterraVault'
    if (Test-Path (Split-Path $stagePortable -Parent)) { Remove-Item (Split-Path $stagePortable -Parent) -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stagePortable | Out-Null
    Copy-Item "$pubDir\*" $stagePortable -Recurse -Force
    Copy-Item (Join-Path $projectRoot 'LICENSE') $stagePortable -Force
    Copy-Item (Join-Path $projectRoot 'THIRD_PARTY_NOTICES.md') $stagePortable -Force
    Compress-Archive -Path $stagePortable -DestinationPath $portableZip -CompressionLevel Optimal
    Remove-Item (Split-Path $stagePortable -Parent) -Recurse -Force

    Write-Host '=== Building NSIS Windows Installer ==='
    $nsisCmd = Get-Command makensis -ErrorAction SilentlyContinue
    $nsisPath = if ($nsisCmd) { $nsisCmd.Source } else { 'D:\Desktop\Logos\.build-cache\nsis-3.10\makensis.exe' }
    if (-not (Test-Path -LiteralPath $nsisPath)) { throw "NSIS makensis not found at $nsisPath" }
    & $nsisPath /V2 /INPUTCHARSET UTF8 'desktop\installer\installer.nsi'
    if ($LASTEXITCODE -ne 0) { throw 'NSIS installer build failed' }

    Write-Host '=== Building Go Server (Windows & Linux amd64) ==='
    Push-Location server
    try {
        & go build -trimpath -ldflags '-s -w' -o (Join-Path $distDir 'runeterravault-server.exe') ./cmd/runeterravault-server
        if ($LASTEXITCODE -ne 0) { throw 'Windows Go server build failed' }
        $prevOS = $env:GOOS; $prevARCH = $env:GOARCH; $prevCGO = $env:CGO_ENABLED
        try {
            $env:GOOS = 'linux'; $env:GOARCH = 'amd64'; $env:CGO_ENABLED = '0'
            & go build -trimpath -ldflags '-s -w' -o (Join-Path $distDir 'runeterravault-server') ./cmd/runeterravault-server
            if ($LASTEXITCODE -ne 0) { throw 'Linux Go server build failed' }
        } finally {
            $env:GOOS = $prevOS; $env:GOARCH = $prevARCH; $env:CGO_ENABLED = $prevCGO
        }
    } finally { Pop-Location }

    Write-Host '=== Creating clean source archive ==='
    $srcZip = Join-Path $distDir 'RuneterraVault-source.zip'
    if (Test-Path $srcZip) { Remove-Item $srcZip -Force }
    & D:\python\python.exe -c @"
import os, zipfile, pathlib
root = pathlib.Path(r'$projectRoot')
out = pathlib.Path(r'$srcZip')
skip_dirs = {'.git', 'bin', 'obj', 'dist', '.tools', '.taste-skill', '__pycache__', '.vs', '.vscode', 'node_modules'}
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as zf:
    for p in root.rglob('*'):
        rel = p.relative_to(root)
        if any(part in skip_dirs for part in rel.parts):
            continue
        if rel.name.lower() in {'design.md', '.env'} or rel.suffix.lower() == '.db':
            continue
        if p.is_file():
            zf.write(p, arcname=str(rel))
"@
    if ($LASTEXITCODE -ne 0) { throw 'Source zip failed' }

    $setupExe = Join-Path $distDir 'RuneterraVault-Setup-1.0.0.exe'
    $manifest = [ordered]@{
        version        = '1.0.0'
        notes          = '符文藏馆RuneterraVault 1.0.0：模块化桌面架构、英雄联盟 WAD/BIN 资源与 3D 模型提取、Wwise 事件语音精确映射与 faster-whisper 智能转写。'
        windows        = '/api/v1/releases/RuneterraVault-Setup-1.0.0.exe'
        windowsSha256  = (Get-FileHash -LiteralPath $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
        portable       = '/api/v1/releases/RuneterraVault-win-x64-1.0.0.zip'
        portableSha256 = (Get-FileHash -LiteralPath $portableZip -Algorithm SHA256).Hash.ToLowerInvariant()
        source         = '/api/v1/releases/RuneterraVault-source.zip'
        sourceSha256   = (Get-FileHash -LiteralPath $srcZip -Algorithm SHA256).Hash.ToLowerInvariant()
        publishedAt    = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    }
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $distDir 'manifest.json'), ($manifest | ConvertTo-Json -Depth 4), $utf8NoBom)

    Get-ChildItem -LiteralPath $distDir -File | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}}
} finally {
    Pop-Location
}
