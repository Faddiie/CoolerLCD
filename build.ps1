# Builds CoolerLCD into the "publish" folder.
#
#   .\build.ps1                      small build; the PC needs the .NET 10 Desktop Runtime
#   .\build.ps1 -SelfContained       includes .NET, so users need nothing else
#   .\build.ps1 -Package             self-contained, plus a zip and (if Inno Setup is
#                                    installed) a setup program in the "dist" folder
param(
    [switch]$SelfContained,
    [switch]$Package
)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Package) { $SelfContained = $true }

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }

$output = Join-Path $PSScriptRoot 'publish'
if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }

$options = @('-c', 'Release', '-o', $output, '-nologo', '-v', 'quiet', '-p:DebugType=none')
if ($SelfContained) { $options += @('-r', 'win-x64', '--self-contained', 'true') }
foreach ($project in 'CoolerLcd.App', 'CoolerLcd.Service') {
    & $dotnet publish (Join-Path $PSScriptRoot "src\$project\$project.csproj") @options
    if ($LASTEXITCODE -ne 0) { throw "Building $project failed." }
}
Copy-Item -Path (Join-Path $PSScriptRoot 'installer\*.ps1') -Destination $output
foreach ($file in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'README.md') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $output
}
Write-Host "Ready in $output."

if (-not $Package) { return }

[xml]$properties = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Directory.Build.props') -Raw
$version = "$($properties.Project.PropertyGroup.Version)".Trim()
$dist = Join-Path $PSScriptRoot 'dist'
if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist | Out-Null

$zip = Join-Path $dist "CoolerLCD-$version-win-x64.zip"
Compress-Archive -Path (Join-Path $output '*') -DestinationPath $zip -CompressionLevel Optimal
Write-Host "Created $zip"

$compiler = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 7\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe"
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $compiler) {
    Write-Warning 'Inno Setup was not found, so no setup program was made. Get it from https://jrsoftware.org'
    return
}
& $compiler "/DAppVersion=$version" /Qp (Join-Path $PSScriptRoot 'installer\CoolerLCD.iss')
if ($LASTEXITCODE -ne 0) { throw 'Making the setup program failed.' }

Get-ChildItem -LiteralPath $dist -File | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name
} | Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Write-Host "Setup program and checksums are in $dist."
