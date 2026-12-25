param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [switch]$SelfContained = $true
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $repoRoot "publish\portable-$Runtime"

Write-Host "Publishing LaptopReinstallKit (GUI + CLI) to $outDir ..." -ForegroundColor Cyan

if (Test-Path $outDir) {
    Remove-Item -Recurse -Force $outDir
}
New-Item -ItemType Directory -Path $outDir | Out-Null

$scFlag = if ($SelfContained) { 'true' } else { 'false' }

dotnet publish (Join-Path $repoRoot 'src\LaptopReinstallKit.App\LaptopReinstallKit.App.csproj') `
    -c $Configuration -r $Runtime `
    --self-contained $scFlag `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -o (Join-Path $outDir 'gui')

dotnet publish (Join-Path $repoRoot 'src\LaptopReinstallKit.Cli\LaptopReinstallKit.Cli.csproj') `
    -c $Configuration -r $Runtime `
    --self-contained $scFlag `
    -p:PublishSingleFile=true `
    -o (Join-Path $outDir 'cli')

Copy-Item -Recurse -Force (Join-Path $repoRoot 'profiles') (Join-Path $outDir 'profiles')
New-Item -ItemType Directory -Force -Path (Join-Path $outDir 'installers') | Out-Null

Write-Host "Portable package created at: $outDir" -ForegroundColor Green
