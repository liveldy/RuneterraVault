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
    & dotnet test desktop\RuneterraVault.sln -c Release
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
    $env:RV_SRC_ROOT = $projectRoot
    $env:RV_SRC_ZIP = $srcZip
    & D:\python\python.exe -c "import os, zipfile, pathlib; root = pathlib.Path(os.environ['RV_SRC_ROOT']); out = pathlib.Path(os.environ['RV_SRC_ZIP']); skip_dirs = {'.git', 'bin', 'obj', 'dist', '.tools', '.taste-skill', '__pycache__', '.vs', '.vscode', 'node_modules'}; zf = zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED); [zf.write(p, arcname=str(p.relative_to(root))) for p in root.rglob('*') if p.is_file() and not any(part in skip_dirs for part in p.relative_to(root).parts) and p.relative_to(root).name.lower() not in {'design.md', '.env'} and p.relative_to(root).suffix.lower() != '.db']; zf.close()"
    if ($LASTEXITCODE -ne 0) { throw 'Source zip failed' }

    $setupExe = Join-Path $distDir 'RuneterraVault-Setup-1.0.0.exe'
    $manifest = [ordered]@{
        version        = '1.0.0'
        notes          = '符文藏馆RuneterraVault 1.0.0：修复3D模型面部透明与缺件贴图（PetBuglet/PetChibiEzreal/PetChibiAnnie/Solid头模）、服务端每日自动快照缓存与秒开预热、Worlds/MSI 官方赛事徽标、树状对阵图、中文名次与纯英文俱乐部简称、面部对齐选手头像及无分页动态滚动、选手+教练头像名牌及 B站/YouTube 双平台对局视频跳转。'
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
