; Setup program for CoolerLCD, built by Inno Setup (https://jrsoftware.org).
; Run:  ..\build.ps1 -Package

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
#define DriverKey "SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO"

[Setup]
AppId={{7B0C2E5A-3F4D-4B8E-9C61-2A5D8E1F6B34}
AppName=CoolerLCD
AppVersion={#AppVersion}
AppPublisher=CoolerLCD contributors
; The sensor service runs with full rights, so the app must live under Program Files.
DefaultDirName={autopf}\CoolerLCD
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=..\LICENSE
SetupIconFile=..\assets\coolerlcd.ico
UninstallDisplayIcon={app}\CoolerLCD.exe
OutputDir=..\dist
OutputBaseFilename=CoolerLCD-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: driver; Description: "Download and install the PawnIO driver by namazso (needed for CPU temperature)"; Check: DriverMissing

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Excludes: "install.ps1,uninstall.ps1"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\CoolerLCD"; Filename: "{app}\CoolerLCD.exe"

[Registry]
; Remove the entry left by an earlier install made with install.ps1.
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\CoolerLCD"; Flags: deletekey

[Run]
Filename: "{app}\CoolerLCD.Service.exe"; Parameters: "install"; StatusMsg: "Starting the sensor service..."; Flags: runhidden waituntilterminated
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\install-driver.ps1"""; StatusMsg: "Downloading and installing the PawnIO driver..."; Tasks: driver; Flags: waituntilterminated
Filename: "{app}\CoolerLCD.exe"; Description: "Open CoolerLCD"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function DriverMissing: Boolean;
begin
  Result := not RegKeyExists(HKLM, '{#DriverKey}');
end;

{ Closes the app and removes the service, so that their files can be replaced. }
procedure StopRunning;
var
  Code: Integer;
  Service: String;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM CoolerLCD.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Service := ExpandConstant('{app}\CoolerLCD.Service.exe');
  if FileExists(Service) then
    Exec(Service, 'uninstall', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunning;
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopRunning;
    RegDeleteValue(HKCU, '{#RunKey}', 'CoolerLCD');
  end;
end;
