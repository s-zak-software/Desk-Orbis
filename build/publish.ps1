<#
  Desk-Orbis release build (installer).

  Usage (from the repository root):
    powershell -ExecutionPolicy Bypass -File build\publish.ps1            # build the setup.exe
    powershell -ExecutionPolicy Bypass -File build\publish.ps1 -Install   # also install/update it on this PC (silent)

  Output (publish\ is git-ignored):
    publish\Desk-Orbis-<ver>-setup.exe    installer (per-user, no admin rights)
    publish\standalone\DeskOrbis.exe      the app itself (self-contained single file, bundled by the installer)
    publish\SHA256SUMS.txt                SHA-256 of the setup.exe (attach it to the GitHub release)

  Requires Inno Setup 6 (winget install JRSoftware.InnoSetup).
  -Install keeps the current autostart setting of this PC.

  Note: this file is ASCII only so that Windows PowerShell 5.1 reads it correctly.
#>
param(
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root    = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\DeskOrbis\DeskOrbis.csproj'
$iss     = Join-Path $root 'installer\DeskOrbis.iss'
$out     = Join-Path $root 'publish'

$dotnet = 'dotnet'
if (-not (Get-Command $dotnet -ErrorAction SilentlyContinue)) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }

$iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
    'C:\Program Files\Inno Setup 6\ISCC.exe'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }

# version from the project file
[xml]$proj = Get-Content $project -Encoding UTF8
$version = ($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $version) { $version = '0.0.0' }
Write-Host "Desk-Orbis $version" -ForegroundColor Cyan

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Path $out | Out-Null

# 1. the app: self-contained single file (no .NET runtime needed on the target PC)
Write-Host 'publishing app ...' -ForegroundColor Cyan
& $dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false -nologo -o (Join-Path $out 'standalone') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

# 2. the installer
Write-Host 'building installer ...' -ForegroundColor Cyan
# the installer reads the version from the published exe (no /DAppVersion needed)
& $iscc /Q $iss | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

$setup = Join-Path $out "Desk-Orbis-$version-setup.exe"

# 3. SHA-256 of the installer (attach it to the GitHub release so users can verify the download)
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
$sums = Join-Path $out 'SHA256SUMS.txt'
[IO.File]::WriteAllText($sums, "$hash  $(Split-Path -Leaf $setup)`n", (New-Object Text.UTF8Encoding $false))

Write-Host ''
Write-Host 'result:' -ForegroundColor Green
'{0,10:N1} MB  {1}' -f ((Get-Item $setup).Length / 1MB), $setup.Substring($root.Length + 1)
"   SHA-256  $hash"

if ($Install) {
    # keep the current autostart choice of this PC
    $run = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Desk-Orbis' -ErrorAction SilentlyContinue
    $tasks = if ($run) { 'autostart' } else { '' }
    Write-Host ''
    Write-Host "installing (tasks: '$tasks') ..." -ForegroundColor Cyan
    # wait for the installer only (-Wait would also wait for the app it restarts, which keeps running)
    $p = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/TASKS=""$tasks""" -PassThru
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { throw "setup failed (exit code $($p.ExitCode))" }
    # the installer restarts the app after a silent install
    Write-Host 'installed and started.' -ForegroundColor Green
}
