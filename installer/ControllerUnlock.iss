; Controller Unlock - Inno Setup installer script
; Built by the GitHub workflow:  ISCC /DAppVersion=1.1.0 installer\ControllerUnlock.iss
; Expects (relative to the repository root):
;   build\Release\ControllerUnlockCP.dll   (CMake)
;   build\apps\ControllerUnlock.exe        (watcher, dotnet build)
;   build\apps\ControllerUnlockSettings.exe

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

; Installer of the previous name ("Moonlight Unlock"); it is removed before installing.
#define OldAppUninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\{2F0C8E4A-6B1D-4E7A-9C3F-8D5B1A7E2C64}_is1"

[Setup]
AppId={{301CA6F8-F8CE-4660-82A1-004247ACAB04}
AppName=Controller Unlock
AppVersion={#AppVersion}
AppPublisher=Xornop
AppPublisherURL=https://github.com/Xornop/WindowsControllerUnlock
DefaultDirName={autopf}\Controller Unlock
DefaultGroupName=Controller Unlock
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=ControllerUnlock-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=Controller Unlock
UninstallDisplayIcon={app}\ControllerUnlockSettings.exe
CloseApplications=no

[Files]
; install.ps1 copies the DLL to System32 and registers it, so the files sit next to it.
Source: "..\build\Release\ControllerUnlockCP.dll";           DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\apps\ControllerUnlock.exe";                DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\apps\ControllerUnlock.exe.config";         DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\apps\ControllerUnlockSettings.exe";        DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\apps\ControllerUnlockSettings.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\install.ps1";   DestDir: "{app}"; Flags: ignoreversion
Source: "..\uninstall.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md";     DestDir: "{app}"; Flags: ignoreversion

[Icons]
; The auto-lock watcher (tray icon); "Click to launch" means starting it from here.
Name: "{group}\Controller Unlock"; Filename: "{app}\ControllerUnlock.exe"; WorkingDir: "{app}"
; Settings asks for administrator rights itself (it writes the protected secret.bin).
Name: "{group}\Controller Unlock Settings"; Filename: "{app}\ControllerUnlockSettings.exe"; WorkingDir: "{app}"
Name: "{group}\Controller Unlock README"; Filename: "{app}\README.md"

[Run]
; Last step: open Settings to set the password and button combo.
Filename: "{app}\ControllerUnlockSettings.exe"; WorkingDir: "{app}"; \
  Description: "Open Controller Unlock Settings to set your password and button combo"; \
  Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\uninstall.ps1"""; \
  Flags: runhidden waituntilterminated; RunOnceId: "ControllerUnlockUninstall"

[UninstallDelete]
; Remove the stored (encrypted) password, settings and logs as well.
Type: filesandordirs; Name: "{commonappdata}\ControllerUnlock"

[Code]
function PowerShell(): String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

// Before copying files: stop a running watcher (its exe would be locked) and silently
// uninstall "Moonlight Unlock", the previous name of this program.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  OldUninstaller: String;
begin
  Result := '';
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ControllerUnlock.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

  if RegQueryStringValue(HKLM, '{#OldAppUninstallKey}', 'UninstallString', OldUninstaller) then
  begin
    OldUninstaller := RemoveQuotes(OldUninstaller);
    if FileExists(OldUninstaller) then
      Exec(OldUninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

// Run install.ps1 (registers the credential provider and the sign-in task) and tell the user
// clearly if that fails, instead of silently finishing with an unregistered provider.
procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    if not Exec(PowerShell(),
                '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\install.ps1') + '"',
                ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    begin
      MsgBox('Registering Controller Unlock failed (exit code ' + IntToStr(ResultCode) + ').' + #13#10 +
             'Run install.ps1 from ' + ExpandConstant('{app}') + ' in an administrator PowerShell to see the error.',
             mbError, MB_OK);
    end;
  end;
end;

// Uninstall: stop the watcher first so its files can be removed.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ControllerUnlock.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
