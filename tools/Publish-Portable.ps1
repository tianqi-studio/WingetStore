<#
.SYNOPSIS
    Builds the portable (unpackaged, self-contained) edition of WingetStore.

.DESCRIPTION
    WinUI 3 unpackaged apps cannot rely on a framework package to resolve
    ms-appx:///Microsoft.UI.Xaml/Themes/themeresources.xaml, and the MSIX
    tool chain does not merge those resources into the app PRI. This script:
      1. builds with WindowsPackageType=None + self-contained runtime
      2. copies the matching Windows App Runtime 1.7 PRI files into the output
      3. assembles a clean dist folder without symbols
      4. zips it for distribution

.PARAMETER Platform
    x64 or ARM64.

.PARAMETER Configuration
    Build configuration, Release by default.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\tools\Publish-Portable.ps1 -Platform x64
#>
param(
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64',

    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\WingetStore\WingetStore.csproj'
$rid = if ($Platform -eq 'x64') { 'win-x64' } else { 'win-arm64' }
$binDir = Join-Path $repoRoot "src\WingetStore\bin\$Platform\$Configuration\net8.0-windows10.0.26100.0\$rid"

# Version comes from the manifest so the script and the package never drift.
$manifestPath = Join-Path $repoRoot 'src\WingetStore\Package.appxmanifest'
$manifestXml = [xml](Get-Content $manifestPath -Raw)
$identity = $manifestXml.SelectSingleNode("//*[local-name()='Identity']")
$version = $identity.GetAttribute('Version')
if ([string]::IsNullOrWhiteSpace($version)) {
    throw 'Cannot read Version from Package.appxmanifest.'
}

$distDir = Join-Path $repoRoot "dist\unpackaged-$Platform"
$zipPath = Join-Path $repoRoot "dist\WingetStore-$version-portable-$Platform.zip"

Write-Host "[1/4] build $Platform / $Configuration"
# dotnet 会把 MSBuild 的进度与告警写到 stderr，Stop 模式会误判为异常，这里临时放宽。
$previousPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& dotnet build $project -c $Configuration `
    -p:Platform=$Platform `
    -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true `
    -p:SelfContained=true `
    -p:PublishSingleFile=false `
    -v:minimal `
    --nologo 2>&1 | Out-Host
$buildExit = $LASTEXITCODE
$ErrorActionPreference = $previousPreference
if ($buildExit -ne 0) {
    throw "dotnet build failed with exit code $buildExit"
}
if (-not (Test-Path (Join-Path $binDir 'WingetStore.exe'))) {
    throw "build output not found: $binDir"
}

Write-Host "[2/4] merge Windows App Runtime 1.7 PRI resources"
$arch = if ($Platform -eq 'x64') { 'X64' } else { 'Arm64' }
$runtime = Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.1.7' |
    Where-Object { $_.Architecture -eq $arch } |
    Select-Object -First 1
if (-not $runtime) {
    $runtime = Get-AppxPackage -Name 'Microsoft.WindowsAppRuntime.1.7' |
        Where-Object { $_.Architecture -eq 'X64' } |
        Select-Object -First 1
}
if (-not $runtime) {
    throw 'Microsoft.WindowsAppRuntime.1.7 is not installed. Install it first: https://aka.ms/windowsappsdk/1.7/latest/windowsappruntimeinstall-x64.exe'
}

foreach ($pri in @('resources.pri', 'Microsoft.UI.pri', 'Microsoft.UI.Xaml.Controls.pri')) {
    $source = Join-Path $runtime.InstallLocation $pri
    if (Test-Path $source) {
        Copy-Item $source (Join-Path $binDir $pri) -Force
        Write-Host "  - $pri"
    }
}

Write-Host "[3/4] assemble $distDir"
if (Test-Path $distDir) {
    Remove-Item $distDir -Recurse -Force
}
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

$skipNames = @('AppPackages', 'publish', 'WingetStore.build.appxrecipe')
Get-ChildItem $binDir -Force |
    Where-Object {
        $_.Name -notlike '*.pdb' -and
        $_.Name -notlike 'startup.log' -and
        $skipNames -notcontains $_.Name
    } |
    Copy-Item -Destination $distDir -Recurse -Force

$fileCount = (Get-ChildItem $distDir -Recurse -File | Measure-Object).Count
Write-Host "  - $fileCount files"

Write-Host "[4/4] create $zipPath"
New-Item -ItemType Directory -Path (Split-Path -Parent $zipPath) -Force | Out-Null
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}

$sevenZip = 'C:\Program Files\7-Zip\7z.exe'
if (Test-Path $sevenZip) {
    & $sevenZip a -tzip $zipPath "$distDir\*" -mx=5 | Out-Null
} else {
    Compress-Archive -Path (Join-Path $distDir '*') -DestinationPath $zipPath -CompressionLevel Optimal
}

$zipSize = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
Write-Host "done: $zipPath ($zipSize MB)"
