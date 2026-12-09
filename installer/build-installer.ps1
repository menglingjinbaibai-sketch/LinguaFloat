param(
    [switch]$SkipPublish,
    [switch]$KeepStaging
)

$ErrorActionPreference = "Stop"

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot ".."))
$csprojPath  = Join-Path $projectRoot "LinguaFloat.csproj"
$icoPath     = Join-Path $projectRoot "assets\LinguaFloat.ico"
$manifest    = Join-Path $PSScriptRoot "setup.manifest"
$setupCs     = Join-Path $PSScriptRoot "LinguaFloatSetup.cs"
$stagingRoot = Join-Path $PSScriptRoot "staging"
$appDir      = Join-Path $stagingRoot "app"
$stubDir     = Join-Path $stagingRoot "stub"
$releaseDir  = Join-Path $projectRoot "release"

Write-Host "=== [1/5] Reading project metadata ===" -ForegroundColor Cyan
[xml]$csproj = Get-Content -Path $csprojPath -Encoding UTF8
$version = ($csproj.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
if ([string]::IsNullOrWhiteSpace($version)) {
    $version = "1.2.0"
}
Write-Host "Product : LinguaFloat v$version (win-x64 Self-Contained)"

if (-not (Test-Path $icoPath)) {
    Write-Host "Generating application icon..." -ForegroundColor Yellow
    & (Join-Path $PSScriptRoot "generate-icon.ps1")
}

New-Item -ItemType Directory -Path $appDir -Force | Out-Null
New-Item -ItemType Directory -Path $stubDir -Force | Out-Null
New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

if (-not $SkipPublish -or -not (Test-Path (Join-Path $appDir "LinguaFloat.exe"))) {
    Write-Host "=== [2/5] Publishing self-contained win-x64 Release executable ===" -ForegroundColor Cyan
    Get-ChildItem -Path $appDir -Force -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    & dotnet publish $csprojPath `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $appDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
} else {
    Write-Host "=== [2/5] Reusing existing published app in staging\app ===" -ForegroundColor DarkCyan
}

$readmeSrc = Join-Path $projectRoot "README.md"
if (Test-Path $readmeSrc) {
    Copy-Item -Path $readmeSrc -Destination (Join-Path $appDir "README.md") -Force
}

Write-Host "=== [3/5] Compiling native GUI Setup & Uninstaller stub ===" -ForegroundColor Cyan
$cscPath = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $cscPath)) {
    throw "Built-in .NET Framework x64 compiler not found at $cscPath"
}

$stubExe = Join-Path $stubDir "SetupStub.exe"
& $cscPath `
    /nologo `
    /codepage:65001 `
    /target:winexe `
    /platform:x64 `
    /optimize+ `
    "/win32icon:$icoPath" `
    "/win32manifest:$manifest" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll `
    "/out:$stubExe" `
    $setupCs

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

Write-Host "=== [4/5] Compressing application payload ===" -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$payloadZip = Join-Path $stubDir "payload.zip"
if (Test-Path $payloadZip) {
    Remove-Item $payloadZip -Force
}
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $appDir,
    $payloadZip,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)

Write-Host "=== [5/5] Assembling standalone Setup.exe & Portable release ===" -ForegroundColor Cyan
$setupOutName    = "LinguaFloat-Setup-$version-x64.exe"
$portableOutName = "LinguaFloat-Portable-$version-x64.exe"
$setupOutPath    = Join-Path $releaseDir $setupOutName
$portableOutPath = Join-Path $releaseDir $portableOutName

$stubLen    = (Get-Item $stubExe).Length
$payloadLen = (Get-Item $payloadZip).Length

$outFs = [System.IO.File]::Open($setupOutPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
try {
    $stubFs = [System.IO.File]::OpenRead($stubExe)
    try { $stubFs.CopyTo($outFs) } finally { $stubFs.Dispose() }

    $zipFs = [System.IO.File]::OpenRead($payloadZip)
    try { $zipFs.CopyTo($outFs) } finally { $zipFs.Dispose() }

    $bw = New-Object System.IO.BinaryWriter($outFs, [System.Text.Encoding]::ASCII, $true)
    try {
        $bw.Write([int64]$stubLen)
        $bw.Write([int64]$payloadLen)
        $magicBytes = [System.Text.Encoding]::ASCII.GetBytes("LFSFX120")
        $bw.Write($magicBytes)
    } finally {
        $bw.Dispose()
    }
} finally {
    $outFs.Dispose()
}

Copy-Item -Path (Join-Path $appDir "LinguaFloat.exe") -Destination $portableOutPath -Force

# Generate SHA256 checksums
$setupHash    = (Get-FileHash -Path $setupOutPath -Algorithm SHA256).Hash.ToLowerInvariant()
$portableHash = (Get-FileHash -Path $portableOutPath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumFile = Join-Path $releaseDir "SHA256SUMS.txt"
@(
    "$setupHash  $setupOutName",
    "$portableHash  $portableOutName"
) | Set-Content -Path $checksumFile -Encoding UTF8

$setupMb    = [Math]::Round((Get-Item $setupOutPath).Length / 1MB, 2)
$portableMb = [Math]::Round((Get-Item $portableOutPath).Length / 1MB, 2)

if (-not $KeepStaging -and (Test-Path $stagingRoot)) {
    Remove-Item -Path $stagingRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "Build Succeeded!" -ForegroundColor Green
Write-Host "  Installer : $setupOutPath ($setupMb MB)" -ForegroundColor Green
Write-Host "  Portable  : $portableOutPath ($portableMb MB)" -ForegroundColor Green
Write-Host "  Checksums : $checksumFile" -ForegroundColor Green
