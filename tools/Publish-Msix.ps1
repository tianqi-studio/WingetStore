<#
.SYNOPSIS
    Builds and packs the MSIX installer for WingetStore.

.DESCRIPTION
    The built-in GenerateAppxPackageOnBuild target omits XAML compiled artifacts
    (.xbf) from the package, which makes the installed app exit right after the
    splash screen with a XamlParseException. This script builds the project, then
    packs the output directory with makeappx so the payload is fully controlled,
    and signs the result with the local development certificate.

.PARAMETER Platform
    x64 or ARM64.

.PARAMETER CertificateSubject
    Subject of the signing certificate stored in CurrentUser\My.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\tools\Publish-Msix.ps1 -Platform x64
#>
param(
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64',

    [string]$Configuration = 'Release',

    [string]$CertificateSubject = 'CN=WingetStoreDev'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\WingetStore\WingetStore.csproj'
$rid = if ($Platform -eq 'x64') { 'win-x64' } else { 'win-arm64' }
$binDir = Join-Path $repoRoot "src\WingetStore\bin\$Platform\$Configuration\net8.0-windows10.0.26100.0\$rid"

$manifestPath = Join-Path $repoRoot 'src\WingetStore\Package.appxmanifest'
$manifestXml = [xml](Get-Content $manifestPath -Raw)
$version = $manifestXml.SelectSingleNode("//*[local-name()='Identity']").GetAttribute('Version')

$payloadDir = Join-Path $repoRoot "artifacts\msix-$Platform\payload"
$msixPath = Join-Path $repoRoot "dist\WingetStore_${version}_$($Platform.ToLower()).msix"

$makeappx = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" -Recurse -Filter makeappx.exe |
    Where-Object { $_.FullName -match '\\x64\\makeappx\.exe$' } |
    Select-Object -First 1
if (-not $makeappx) {
    throw 'makeappx.exe not found in Microsoft.Windows.SDK.BuildTools package.'
}

$signtool = Get-ChildItem "$env:USERPROFILE\.nuget\packages\microsoft.windows.sdk.buildtools" -Recurse -Filter signtool.exe |
    Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
    Select-Object -First 1
if (-not $signtool) {
    throw 'signtool.exe not found in Microsoft.Windows.SDK.BuildTools package.'
}

Write-Host "[1/5] build $Platform / $Configuration"
$previousPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& dotnet build $project -c $Configuration -p:Platform=$Platform -v:minimal --nologo 2>&1 | Out-Host
$buildExit = $LASTEXITCODE
$ErrorActionPreference = $previousPreference
if ($buildExit -ne 0) {
    throw "dotnet build failed with exit code $buildExit"
}

$exe = Join-Path $binDir 'WingetStore.exe'
$manifest = Join-Path $binDir 'AppxManifest.xml'
if (-not (Test-Path $exe)) { throw "missing $exe" }
if (-not (Test-Path $manifest)) { throw "missing $manifest" }

Write-Host "[2/5] stage payload"
if (Test-Path $payloadDir) { Remove-Item $payloadDir -Recurse -Force }
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null

$skipNames = @('AppPackages', 'publish', 'WingetStore.build.appxrecipe')
Get-ChildItem $binDir -Force |
    Where-Object {
        $_.Name -notlike '*.pdb' -and
        $skipNames -notcontains $_.Name
    } |
    Copy-Item -Destination $payloadDir -Recurse -Force

$xbf = Get-ChildItem $payloadDir -Recurse -Filter *.xbf
Write-Host "  payload files: $((Get-ChildItem $payloadDir -Recurse -File | Measure-Object).Count), xbf: $($xbf.Count)"
if ($xbf.Count -eq 0) {
    throw 'No .xbf files in payload; the app would crash right after launch.'
}

Write-Host "[3/5] pack msix"
New-Item -ItemType Directory -Path (Split-Path -Parent $msixPath) -Force | Out-Null
if (Test-Path $msixPath) { Remove-Item $msixPath -Force }
& $makeappx.FullName pack /d $payloadDir /p $msixPath /o | Out-Host
if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE" }

Write-Host "[4/5] sign"
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $CertificateSubject } | Select-Object -First 1
if (-not $cert) { throw "signing certificate not found: $CertificateSubject" }
& $signtool.FullName sign /fd SHA256 /sha1 $cert.Thumbprint $msixPath | Out-Host
if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE" }

Write-Host "[5/5] verify"
$xbfInPackage = (& $makeappx.FullName unpack /p $msixPath /d (Join-Path $repoRoot "artifacts\msix-$Platform\verify") /o 2>&1) ; $null = $xbfInPackage
$verifyXbf = Get-ChildItem (Join-Path $repoRoot "artifacts\msix-$Platform\verify") -Recurse -Filter *.xbf -ErrorAction SilentlyContinue
if ($verifyXbf.Count -eq 0) {
    throw 'Verification failed: no .xbf inside the produced package.'
}

$size = [math]::Round((Get-Item $msixPath).Length / 1MB, 1)
Write-Host "done: $msixPath ($size MB, $($verifyXbf.Count) xbf inside)"
