; Inno Setup 6 script. Build first with build.cmd, then: ISCC installer\ProInput.iss
#define AppName "ProInput"
#define AppVer "0.13.0"
[Setup]
AppId={{6B7A2F0E-52D4-4B53-9C0A-4C1D8E3A7F10}
AppName={#AppName}
AppVersion={#AppVer}
DefaultDirName={autopf}\ProInput
DefaultGroupName={#AppName}
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
OutputDir=..\dist
OutputBaseFilename=ProInput-Setup-{#AppVer}
Compression=lzma2
SetupIconFile=..\src\ProInput.App\Assets\ProInput.ico
UninstallDisplayIcon={app}\ProInput.exe
CloseApplications=force
RestartApplications=no
LicenseFile=..\LICENSE
InfoBeforeFile=..\licenses\THIRD-PARTY-NOTICE.txt
AppPublisher=Damosgore
AppPublisherURL=https://github.com/Damosgore/ProInput_Beta
AppSupportURL=https://github.com/Damosgore/ProInput_Beta/issues
AppCopyright=Copyright (C) 2026 Damosgore - GPL-3.0
[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
[Files]
Source: "..\dist\ProInput\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\ProInput.exe"
Name: "{group}\ProInput Recovery"; Filename: "{app}\ProInput.exe"; Parameters: "--recovery"; Comment: "Get the physical pad back"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\ProInput.exe"; Tasks: desktop
[Tasks]
Name: "desktop"; Description: "{cm:CreateDesktopIcon}"
[InstallDelete]
Type: files; Name: "{app}\RLInputLab.exe"
Type: files; Name: "{app}\RLInputLab.Core.dll"
Type: files; Name: "{app}\RLInputLab.Core.pdb"
Type: files; Name: "{autodesktop}\RL Input Lab.lnk"
[UninstallRun]
Filename: "schtasks.exe"; Parameters: "/Delete /TN ProInput /F"; Flags: runhidden; RunOnceId: "DelTask"
[Run]
Filename: "{app}\ProInput.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent shellexec

[Code]
// The program usually stays alive in the notification area (close-to-tray, start with Windows), so its files are locked
// during an update or an uninstall. Closing the window only hides it, so ask the running copy to quit, wait, then force.
function ProInputRunning: Boolean;
var rc: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\cmd.exe'),
    '/C tasklist /NH /FI "IMAGENAME eq ProInput.exe" | find /I "ProInput.exe"', '', SW_HIDE, ewWaitUntilTerminated, rc) and (rc = 0);
end;

procedure StopProInput;
var rc, i: Integer; exe: String;
begin
  exe := ExpandConstant('{app}\ProInput.exe');
  if ProInputRunning then
  begin
    if FileExists(exe) then Exec(exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, rc);
    for i := 1 to 40 do          // up to 10 s for a clean shutdown
    begin
      if not ProInputRunning then Break;
      Sleep(250);
    end;
    if ProInputRunning then
      Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM ProInput.exe', '', SW_HIDE, ewWaitUntilTerminated, rc);
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM RLInputLab.exe', '', SW_HIDE, ewWaitUntilTerminated, rc);   // old name
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopProInput;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopProInput;
  Result := True;
end;
