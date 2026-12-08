$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Push-Location $projectRoot
try {
    $distDir = Join-Path $projectRoot 'dist'
    $pubDir = Join-Path $distDir 'publish\win-x64'
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null
    if (Test-Path $pubDir) { Remove-Item $pubDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pubDir | Out-Null

    Write-Host '=== Building Responsive Web Client & Android APK ==='
    Push-Location (Join-Path $projectRoot 'web')
    try {
        if (Test-Path 'dist') { Remove-Item 'dist' -Recurse -Force }
        & npm run build
        if ($LASTEXITCODE -ne 0) { throw 'Web client Vite build failed' }
    } finally { Pop-Location }

    $webappDir = Join-Path $projectRoot 'server\internal\server\webapp'
    if (Test-Path $webappDir) { Remove-Item $webappDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $webappDir | Out-Null
    Copy-Item (Join-Path $projectRoot 'web\dist\*') $webappDir -Recurse -Force

    $androidAssetsDir = Join-Path $projectRoot 'android\app\src\main\assets'
    if (Test-Path $androidAssetsDir) { Remove-Item $androidAssetsDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $androidAssetsDir | Out-Null
    Copy-Item (Join-Path $projectRoot 'web\dist\*') $androidAssetsDir -Recurse -Force

    $androidApk = Join-Path $distDir 'RuneterraVault-1.0.1.apk'
    if (Test-Path $androidApk) { Remove-Item $androidApk -Force }
    $gradleBin = (Get-Item "C:\Users\Nelson\.gradle\wrapper\dists\gradle-8.11.1-all\*\gradle-8.11.1\bin\gradle.bat" -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
    if (-not $gradleBin) { $gradleBin = (Get-Command gradle -ErrorAction SilentlyContinue).Source }
    if (-not $gradleBin) { throw 'Gradle 8.11.1 binary not found for Android APK build' }
    $prevJavaHome = $env:JAVA_HOME
    $prevPath = $env:Path
    if (Test-Path 'D:\JAVA21') { $env:JAVA_HOME = 'D:\JAVA21' }
    if ($env:JAVA_HOME) { $env:Path = "$($env:JAVA_HOME)\bin;$prevPath" }
    Push-Location (Join-Path $projectRoot 'android')
    try {
        & $gradleBin assembleDebug --no-daemon
        if ($LASTEXITCODE -ne 0) { throw 'Android APK Gradle build failed' }
    } finally {
        Pop-Location
        $env:JAVA_HOME = $prevJavaHome
        $env:Path = $prevPath
    }
    Copy-Item (Join-Path $projectRoot 'android\app\build\outputs\apk\debug\app-debug.apk') $androidApk -Force

    Write-Host '=== Running .NET & Go test suites ==='
    & dotnet test desktop\RuneterraVault.sln -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Desktop integration tests failed' }

    Push-Location server
    try {
        & go test -count=1 ./...
        if ($LASTEXITCODE -ne 0) { throw 'Go server tests failed' }
    } finally { Pop-Location }

    Write-Host '=== Publishing Windows x64 self-contained desktop ==='
    $appObjRelease = Join-Path $projectRoot 'desktop\src\RuneterraVault.App\obj\Release'
    if (Test-Path $appObjRelease) { Remove-Item $appObjRelease -Recurse -Force }
    & dotnet publish desktop\src\RuneterraVault.App\RuneterraVault.App.csproj `
        -c Release -r win-x64 --self-contained true `
        -p:PublishReadyToRun=true -p:DebugType=None -p:DebugSymbols=false `
        -o $pubDir
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

    # Verify embedded requireAdministrator manifest in final apphost binary
    $pubExe = Join-Path $pubDir 'RuneterraVault.exe'
    $exeText = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($pubExe))
    if ($exeText -notmatch 'requireAdministrator') {
        throw 'Published RuneterraVault.exe is missing requireAdministrator manifest!'
    }

    # Ensure whisper_worker.py is placed under tools\ in publish directory
    $toolsPub = Join-Path $pubDir 'tools'
    New-Item -ItemType Directory -Force -Path $toolsPub | Out-Null
    Copy-Item (Join-Path $projectRoot 'desktop\tools\whisper_worker.py') (Join-Path $toolsPub 'whisper_worker.py') -Force

    Write-Host '=== Building portable win-x64 ZIP ==='
    $portableZip = Join-Path $distDir 'RuneterraVault-win-x64-1.0.1.zip'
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
    & D:\python\python.exe -c "import os, zipfile, pathlib; root = pathlib.Path(os.environ['RV_SRC_ROOT']); out = pathlib.Path(os.environ['RV_SRC_ZIP']); skip_dirs = {'.git', 'bin', 'obj', 'dist', '.tools', '.taste-skill', '__pycache__', '.vs', '.vscode', 'node_modules', '.gradle', 'build', 'shots-check', 'shots-verify-bin'}; zf = zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED); [zf.write(p, arcname=str(p.relative_to(root))) for p in root.rglob('*') if p.is_file() and not any(part in skip_dirs for part in p.relative_to(root).parts) and p.relative_to(root).name.lower() not in {'design.md', '.env', 'load.mp4', 'local.properties'} and p.relative_to(root).suffix.lower() != '.db']; zf.close()"
    if ($LASTEXITCODE -ne 0) { throw 'Source zip failed' }

    $setupExe = Join-Path $distDir 'RuneterraVault-Setup-1.0.1.exe'
    $manifest = [ordered]@{
        version        = '1.0.1'
        notes          = '符文藏馆 RuneterraVault 1.0.1：默认以管理员权限单次启动免重复提权；全面更新海克斯大乱斗最新梯度/强化的多源实时数据，对局辅助支持 2999 局内实时同步关键海克斯选择；联盟桌宠移除底部悬浮条、修正小小英雄仰视视角、新增自主桌面漫步与动作自适应防裁剪。'
        windows        = '/api/v1/releases/RuneterraVault-Setup-1.0.1.exe'
        windowsSha256  = (Get-FileHash -LiteralPath $setupExe -Algorithm SHA256).Hash.ToLowerInvariant()
        portable       = '/api/v1/releases/RuneterraVault-win-x64-1.0.1.zip'
        portableSha256 = (Get-FileHash -LiteralPath $portableZip -Algorithm SHA256).Hash.ToLowerInvariant()
        android        = '/api/v1/releases/RuneterraVault-1.0.1.apk'
        androidSha256  = (Get-FileHash -LiteralPath $androidApk -Algorithm SHA256).Hash.ToLowerInvariant()
        web            = '/'
        source         = '/api/v1/releases/RuneterraVault-source.zip'
        sourceSha256   = (Get-FileHash -LiteralPath $srcZip -Algorithm SHA256).Hash.ToLowerInvariant()
        publishedAt    = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    }
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $distDir 'manifest.json'), ($manifest | ConvertTo-Json -Depth 4), $utf8NoBom)

    $sumLines = Get-ChildItem -LiteralPath $distDir -File | Where-Object { $_.Name -ne 'sha256sums.txt' } | Sort-Object Name | ForEach-Object {
        $h = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$h  $($_.Name)"
    }
    [System.IO.File]::WriteAllText((Join-Path $distDir 'sha256sums.txt'), (($sumLines -join "`n") + "`n"), $utf8NoBom)

    Get-ChildItem -LiteralPath $distDir -File | Select-Object Name, @{N='SizeMB';E={[math]::Round($_.Length/1MB,2)}}
} finally {
    Pop-Location
}
