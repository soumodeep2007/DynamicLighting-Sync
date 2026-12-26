param(
    [switch]$PackOnly,
    [bool]$SelfContained = $true
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$outDir = Join-Path $root 'out'
$pubDir = Join-Path $outDir 'publish'
$stageDir = Join-Path $outDir 'msix_stage'
$msixPath = Join-Path $outDir 'DynamicLightingSync.msix'
$cerPath = Join-Path $outDir 'DynamicLightingSync.cer'

function Find-DotNet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        'C:\Program Files\dotnet\dotnet.exe',
        (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    throw "dotnet SDK 8 not found. Install Microsoft.DotNet.SDK.8 first."
}

function Find-SdkTool([string]$toolName) {
    $kits = 'C:\Program Files (x86)\Windows Kits\10\bin'
    if (Test-Path $kits) {
        $found = Get-ChildItem $kits -Recurse -Filter $toolName -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    $nugetTools = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.windows.sdk.buildtools'
    if (Test-Path $nugetTools) {
        $found = Get-ChildItem $nugetTools -Recurse -Filter $toolName -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw "$toolName not found in Windows Kits or NuGet cache. Run 'dotnet restore' first."
}

function Ensure-Assets([string]$assetsDir) {
    New-Item -ItemType Directory -Force -Path $assetsDir | Out-Null
    $srcAssets = Join-Path $PSScriptRoot 'Assets'
    $master = Join-Path $srcAssets 'logo_master.png'
    Add-Type -AssemblyName System.Drawing
    $specs = @(
        @{ Name = 'Square44x44Logo.png'; Size = 44 },
        @{ Name = 'Square150x150Logo.png'; Size = 150 },
        @{ Name = 'StoreLogo.png'; Size = 50 }
    )
    if (Test-Path $master) {
        $srcImg = [System.Drawing.Image]::FromFile($master)
        try {
            foreach ($s in $specs) {
                $dest = Join-Path $assetsDir $s.Name
                $sz = $s.Size
                $bmp = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
                $g = [System.Drawing.Graphics]::FromImage($bmp)
                $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $g.DrawImage($srcImg, 0, 0, $sz, $sz)
                $bmp.Save($dest, [System.Drawing.Imaging.ImageFormat]::Png)
                $g.Dispose(); $bmp.Dispose()
            }
        } finally { $srcImg.Dispose() }
        return
    }
    foreach ($s in $specs) {
        $existing = Join-Path $srcAssets $s.Name
        $dest = Join-Path $assetsDir $s.Name
        if (Test-Path $existing) { Copy-Item $existing $dest -Force }
    }
}

$dotnet = Find-DotNet
Write-Host "[1/5] Restoring & publishing .NET 8 WPF app..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
if (Test-Path $pubDir) { Remove-Item $pubDir -Recurse -Force }
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }

& $dotnet restore (Join-Path $root 'DynamicLightingSync.csproj') --source https://api.nuget.org/v3/index.json
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }

$scFlag = if ($SelfContained) { 'true' } else { 'false' }
& $dotnet publish (Join-Path $root 'DynamicLightingSync.csproj') -c Release -r win-x64 --self-contained $scFlag -o $pubDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

$makeappx = Find-SdkTool 'makeappx.exe'
$signtool = Find-SdkTool 'signtool.exe'

Write-Host "[2/6] Staging MSIX package..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
Copy-Item -Path (Join-Path $pubDir '*') -Destination $stageDir -Recurse -Force
Copy-Item -Path (Join-Path $root 'Package\AppXManifest.xml') -Destination (Join-Path $stageDir 'AppXManifest.xml') -Force
Ensure-Assets (Join-Path $stageDir 'Assets')
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir 'public') | Out-Null

Write-Host "[3/6] Ensuring self-signed certificate & signing payload binaries..." -ForegroundColor Cyan
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq 'CN=DynamicLightingSyncDev' -and $_.HasPrivateKey } | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate `
        -Type Custom `
        -Subject 'CN=DynamicLightingSyncDev' `
        -KeyUsage DigitalSignature `
        -FriendlyName 'DynamicLighting Sync Dev Signing' `
        -CertStoreLocation 'Cert:\CurrentUser\My' `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}
Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null

$stageExe = Join-Path $stageDir 'DynamicLightingSync.exe'
$stageDll = Join-Path $stageDir 'DynamicLightingSync.dll'
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $stageExe $stageDll
if ($LASTEXITCODE -ne 0) { throw "signtool sign failed on staged DynamicLightingSync.exe / DynamicLightingSync.dll." }

Write-Host "[4/6] Packing MSIX..." -ForegroundColor Cyan
& $makeappx pack /o /d $stageDir /p $msixPath
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed." }

Write-Host "[5/6] Signing MSIX..." -ForegroundColor Cyan
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $msixPath
if ($LASTEXITCODE -ne 0) { throw "signtool sign failed on MSIX." }

if ($PackOnly) {
    Write-Host "PackOnly complete: $msixPath" -ForegroundColor Green
    exit 0
}

Write-Host "[6/6] Installing certificate & MSIX package..." -ForegroundColor Cyan
$tpTrusted = $null -ne (Get-ChildItem Cert:\LocalMachine\TrustedPeople -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint })
$rootTrusted = $null -ne (Get-ChildItem Cert:\LocalMachine\Root -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint })
if (-not ($tpTrusted -and $rootTrusted)) {
    $isAdmin = (New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($isAdmin) {
        Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
        Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null
    } else {
        Write-Host "Requesting administrator elevation to trust self-signed certificate in LocalMachine\TrustedPeople & Root..." -ForegroundColor Yellow
        $cmd = "Import-Certificate -FilePath '$cerPath' -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null; Import-Certificate -FilePath '$cerPath' -CertStoreLocation 'Cert:\LocalMachine\Root' | Out-Null"
        Start-Process powershell -Verb RunAs -Wait -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $cmd)
    }
}

Get-AppxPackage -Name 'DynamicLightingSync' | Remove-AppxPackage -ErrorAction SilentlyContinue
Add-AppxPackage -Path $msixPath -ForceApplicationShutdown
Write-Host "Installed DynamicLighting Sync! Open Windows Settings -> Personalization -> Dynamic Lighting -> Background light control and move 'DynamicLighting Sync' to #1." -ForegroundColor Green
