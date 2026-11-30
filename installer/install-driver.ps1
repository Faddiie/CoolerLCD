# Downloads the official PawnIO driver installer, checks it, and installs it.
# CPU temperature readings need this driver. It is made by namazso
# (https://pawnio.eu) and is not part of CoolerLCD.
#
#   .\install-driver.ps1                           download, check and install
#   .\install-driver.ps1 -CheckOnly -File x.exe    only check a file you already have
param(
    [switch]$CheckOnly,
    [string]$File
)
$ErrorActionPreference = 'Stop'

# One exact release. To move to a newer one, update all three values together.
$version = '2.2.0'
$url = "https://github.com/namazso/PawnIO.Setup/releases/download/$version/PawnIO_setup.exe"
$sha256 = '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032'
$publisher = 'CN=namazso.eu, O=namazso,'

function Test-DriverInstaller([string]$Path) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $sha256) {
        throw 'The file is not the expected PawnIO installer (fingerprint differs). Nothing was run.'
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike "*$publisher*") {
        throw "The installer's digital signature is not valid. Nothing was run."
    }
}

if ($CheckOnly) {
    if (-not $File) { throw 'Give the file to check with -File.' }
    Test-DriverInstaller $File
    Write-Host 'The file is the expected PawnIO installer with a valid signature.'
    return
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrator = (New-Object Security.Principal.WindowsPrincipal $identity).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $administrator) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoExit -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    return
}

if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO') {
    Write-Host 'The PawnIO driver is already installed.'
}
else {
    # A new folder under Program Files, so that no ordinary program can swap the
    # file between the check and the moment it runs.
    $folder = Join-Path $env:ProgramFiles ('CoolerLCD-driver-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $folder | Out-Null
    try {
        $setup = Join-Path $folder 'PawnIO_setup.exe'
        Write-Host "Downloading PawnIO $version from github.com ..."
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -Uri $url -OutFile $setup -UseBasicParsing
        Test-DriverInstaller $setup

        Write-Host 'Installing the driver ...'
        # The same switches the Windows package manager (winget) uses for PawnIO.
        $process = Start-Process -FilePath $setup -ArgumentList '-install', '-silent' -Wait -PassThru
        if ($process.ExitCode -eq 3010) {
            Write-Host 'Installed. Restart Windows to finish.'
        }
        elseif ($process.ExitCode -ne 0) {
            throw "The PawnIO installer reported error $($process.ExitCode)."
        }
        else {
            Write-Host 'Driver installed.'
        }
    }
    finally {
        Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# The sensor service looks for the driver when it starts.
if (Get-Service -Name CoolerLcdSensors -ErrorAction SilentlyContinue) {
    Restart-Service -Name CoolerLcdSensors
}
