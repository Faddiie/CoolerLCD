# Removes CoolerLCD. Your settings in %APPDATA%\CoolerLCD are kept.
$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrator = (New-Object Security.Principal.WindowsPrincipal $identity).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $administrator) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    return
}

$target = Join-Path $env:ProgramFiles 'CoolerLCD'
$service = Join-Path $target 'CoolerLCD.Service.exe'

Get-Process -Name 'CoolerLCD' -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path -LiteralPath $service) {
    & $service uninstall
    if ($LASTEXITCODE -ne 0) { throw 'The sensor service could not be removed.' }
}

# Remove "Start with Windows" only if it points at this installation.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$entry = (Get-ItemProperty -Path $run -Name CoolerLCD -ErrorAction SilentlyContinue).CoolerLCD
if ($entry -like "`"$target\*") { Remove-ItemProperty -Path $run -Name CoolerLCD }

$link = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'CoolerLCD.lnk'
if (Test-Path -LiteralPath $link) { Remove-Item -LiteralPath $link }
Remove-Item -Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\CoolerLCD' -ErrorAction SilentlyContinue

Set-Location $env:TEMP
Start-Sleep -Seconds 1
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
Write-Host 'CoolerLCD has been removed.'
Write-Host 'The PawnIO driver was left in place because other programs may use it.'
Write-Host 'To remove it, use Windows Settings > Apps.'
