# Installs CoolerLCD for this PC: copies it to Program Files, adds the sensor
# service and a Start menu shortcut. Asks for administrator rights.
$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrator = (New-Object Security.Principal.WindowsPrincipal $identity).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $administrator) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    return
}

$source = $PSScriptRoot
$target = Join-Path $env:ProgramFiles 'CoolerLCD'
$app = Join-Path $target 'CoolerLCD.exe'
$service = Join-Path $target 'CoolerLCD.Service.exe'

foreach ($file in 'CoolerLCD.exe', 'CoolerLCD.Service.exe', 'uninstall.ps1', 'install-driver.ps1') {
    if (-not (Test-Path -LiteralPath (Join-Path $source $file))) {
        throw "$file is missing next to this script. Run build.ps1 first, then install from the publish folder."
    }
}
if ($source.TrimEnd('\') -eq $target) { throw 'Run the installer from the downloaded or built folder.' }

# Replace an earlier installation.
Get-Process -Name 'CoolerLCD' -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path -LiteralPath $service) {
    & $service uninstall
    if ($LASTEXITCODE -ne 0) { throw 'The old sensor service could not be removed.' }
}
Start-Sleep -Seconds 1
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }

New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse

& $service install
if ($LASTEXITCODE -ne 0) { throw 'The sensor service could not be installed.' }

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut(
    (Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'CoolerLCD.lnk'))
$shortcut.TargetPath = $app
$shortcut.WorkingDirectory = $target
$shortcut.Save()

# List the app under Settings > Apps so it can be removed there.
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\CoolerLCD'
New-Item -Path $key -Force | Out-Null
$uninstall = "powershell.exe -ExecutionPolicy Bypass -File `"$target\uninstall.ps1`""
Set-ItemProperty -Path $key -Name DisplayName -Value 'CoolerLCD'
Set-ItemProperty -Path $key -Name DisplayVersion -Value ((Get-Item $app).VersionInfo.ProductVersion -replace '\+.*$')
Set-ItemProperty -Path $key -Name DisplayIcon -Value $app
Set-ItemProperty -Path $key -Name InstallLocation -Value $target
Set-ItemProperty -Path $key -Name UninstallString -Value $uninstall
Set-ItemProperty -Path $key -Name NoModify -Value 1 -Type DWord
Set-ItemProperty -Path $key -Name NoRepair -Value 1 -Type DWord

if (-not (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO')) {
    Write-Host ''
    Write-Host 'CPU temperature needs the PawnIO driver, a Windows driver made by namazso (https://pawnio.eu).'
    if ((Read-Host 'Download it from github.com and install it now? [y/N]') -match '^\s*y') {
        try {
            & (Join-Path $target 'install-driver.ps1')
        }
        catch {
            Write-Warning "The driver was not installed: $($_.Exception.Message)"
        }
    }
    else {
        Write-Host 'Skipped. You can install it later with the button in the app.'
    }
}

Write-Host ''
Write-Host "CoolerLCD is installed in $target. Open it from the Start menu."
