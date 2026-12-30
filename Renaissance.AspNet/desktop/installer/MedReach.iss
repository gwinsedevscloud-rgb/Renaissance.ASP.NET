; Makes MedReach-Setup.exe: the program, its own copy of .NET, and the database (SQL Server Express LocalDB).
; Built by .github/workflows/desktop.yml. Patient records are never part of it, and removing MedReach keeps them.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef Source
  #define Source "..\..\artifacts\desktop"
#endif

[Setup]
AppId={{6B0C1F7E-3D0B-4E57-9B63-2B0C6F6D7A11}
AppName=MedReach
AppVersion={#AppVersion}
AppPublisher=MedReach
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf64}\MedReach
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputBaseFilename=MedReach-Setup
SetupIconFile=..\MedReach.Desktop\medreach.ico
UninstallDisplayIcon={app}\MedReach.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Messages]
FinishedLabel=MedReach is installed.%n%nOpen it, connect this computer once with an administrator or M&E Officer account from the online website, and it brings your outreach.%n%nAlways use the same Windows account on this computer: the records belong to it.

[InstallDelete]
; Files that a newer version no longer has must not stay behind.
Type: filesandordirs; Name: "{app}\api"
Type: filesandordirs; Name: "{app}\web"
Type: filesandordirs; Name: "{app}\field"
Type: filesandordirs; Name: "{app}\runtime"

[Files]
Source: "{#Source}\app\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Source}\prereq\SqlLocalDB.msi"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedsDatabase
Source: "prepare-disk.ps1"; DestDir: "{tmp}"; Flags: deleteafterinstall

[Icons]
Name: "{autoprograms}\MedReach"; Filename: "{app}\MedReach.exe"
Name: "{autodesktop}\MedReach"; Filename: "{app}\MedReach.exe"

[Run]
; Only computers and tablets on the same Wi-Fi may connect, never the internet.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""MedReach Desktop"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""MedReach Desktop"" dir=in action=allow protocol=TCP localport=5121,5280,5281 remoteip=localsubnet profile=any"; Flags: runhidden; StatusMsg: "Letting tablets on the Wi-Fi connect..."
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""MedReach Desktop"" dir=in action=allow protocol=UDP localport=5353 remoteip=localsubnet profile=any"; Flags: runhidden
Filename: "{app}\MedReach.exe"; Description: "Open MedReach"; Flags: nowait postinstall runasoriginaluser; Check: not NeedRestart

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""MedReach Desktop"""; Flags: runhidden; RunOnceId: "Firewall"

[Code]
var
  RestartNeeded: Boolean;

function NeedsDatabase: Boolean;
begin
  Result := not FileExists(ExpandConstant('{commonpf64}\Microsoft SQL Server\160\Tools\Binn\SqlLocalDB.exe'));
end;

function NeedRestart: Boolean;
begin
  Result := RestartNeeded;
end;

function StillOpen: Boolean;
var
  Tries: Integer;
begin
  // MedReach closes itself for an update; give it time to stop its servers.
  Tries := 0;
  while CheckForMutexes('MedReachDesktop') and (Tries < 80) and WizardSilent do
  begin
    Sleep(500);
    Tries := Tries + 1;
  end;
  Result := CheckForMutexes('MedReachDesktop');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if StillOpen then
    Result := 'MedReach is open. Close it, also from the small icons beside the clock, and run this installer again.';
end;

function InitializeUninstall: Boolean;
begin
  Result := not CheckForMutexes('MedReachDesktop');
  if not Result then
    MsgBox('Close MedReach first, then remove it.', mbInformation, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;

  if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\prepare-disk.ps1') + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    RestartNeeded := Code = 10;

  if NeedsDatabase then
  begin
    WizardForm.StatusLabel.Caption := 'Installing the database...';
    if not Exec(ExpandConstant('{sys}\msiexec.exe'),
        '/i "' + ExpandConstant('{tmp}\SqlLocalDB.msi') + '" /qn /norestart IACCEPTSQLLOCALDBLICENSETERMS=YES', '', SW_HIDE, ewWaitUntilTerminated, Code) then
      Code := -1;
    if Code = 3010 then
      RestartNeeded := True
    else if Code <> 0 then
      SuppressibleMsgBox('The database could not be installed (code ' + IntToStr(Code) + '). Restart Windows and run this installer again.', mbError, MB_OK, IDOK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    MsgBox('MedReach is removed. The patient records on this computer were kept in your Windows account, under AppData\Local\MedReach. Installing MedReach again brings them back.', mbInformation, MB_OK);
end;
