; Inno Setup 6 script — per-user install, no admin rights, no drivers (FR-13, NFR-03).
; Build with installer\build.ps1 (publishes the app, then compiles this script).

#define AppName "Wireless Mouse Battery Hub"
#define AppExe "WirelessMouseBatteryHub.exe"
#define RunValue "WirelessMouseBatteryHub"
#define LegacyRunValue "PeripheralBatteryMonitor"
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

[Setup]
AppId={{6B0F3C1E-8E4B-4F5C-9A51-2D7C4E0B9A13}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Wireless Mouse Battery Hub
DefaultDirName={localappdata}\Programs\WirelessMouseBatteryHub
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\artifacts\installer
OutputBaseFilename=WirelessMouseBatteryHub-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Tray.Windows\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
; Restart Manager closes a running instance during upgrade/uninstall; --exit (below) is the graceful path.
CloseApplications=yes
RestartApplications=no

[Tasks]
; Checked by default; the user can untick it here or change it later in the app.
Name: "startup"; Description: "Start automatically when I sign in to Windows"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; Created only when the task is selected; the app can toggle it later from Settings.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#AppExe}"" --startup"; Tasks: startup
; Always remove startup registration on uninstall, even if it was enabled later from the app.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#RunValue}"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"; ValueType: none; ValueName: "{#RunValue}"; Flags: uninsdeletevalue dontcreatekey
; Entries from builds before the rename.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#LegacyRunValue}"; Flags: deletevalue uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--exit"; Flags: runhidden waituntilterminated; RunOnceId: "StopApp"

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
  Exe: String;
begin
  // Upgrade: ask a running instance to quit gracefully so its tray icons are removed.
  Exe := ExpandConstant('{localappdata}\Programs\WirelessMouseBatteryHub\{#AppExe}');
  if FileExists(Exe) then
    Exec(Exe, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ConfigDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // Config policy: settings are kept by default so a reinstall restores them; the user may remove them.
    ConfigDir := ExpandConstant('{localappdata}\WirelessMouseBatteryHub');
    if DirExists(ConfigDir) then
      if UninstallSilent() then
        Log('Keeping settings in ' + ConfigDir)
      else if MsgBox('Also delete your settings and logs?' + #13#10 + ConfigDir + #13#10#13#10 +
                     'Choose No to keep them for a future reinstall.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(ConfigDir, True, True, True);
  end;
end;
