#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif

[Setup]
AppId={{B9C3E7A1-4F2B-4D8C-9E15-7A3D6C8F2B41}
AppName=Kraken Audio Daemon
AppVersion={#AppVersion}
AppPublisher=Baris (kellogx)
AppPublisherURL=https://github.com/kellogx/kraken-audio-daemon
AppSupportURL=https://github.com/kellogx/kraken-audio-daemon/issues
AppUpdatesURL=https://github.com/kellogx/kraken-audio-daemon/releases
DefaultDirName={autopf}\KrakenAudioDaemon
DefaultGroupName=Kraken Audio Daemon
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
LicenseFile=..\LICENSE
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\KrakenAudioDaemon.exe
UninstallDisplayName=Kraken Audio Daemon
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
OutputBaseFilename=KrakenAudioDaemon-v{#AppVersion}-Setup

[Tasks]
Name: "autostart"; Description: "Start automatically when Windows starts"; Flags: checkedonce

[Files]
Source: "..\KrakenAudioDaemon.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Kraken Audio Daemon"; Filename: "{app}\KrakenAudioDaemon.exe"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KrakenAudioDaemon"; ValueData: """{app}\KrakenAudioDaemon.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[UninstallDelete]
Type: files; Name: "{app}\daemon.log"
Type: files; Name: "{app}\config.ini"

[Run]
Filename: "{app}\KrakenAudioDaemon.exe"; Description: "Launch Kraken Audio Daemon now"; Flags: nowait postinstall skipifsilent

[Code]
procedure StopRunningDaemon();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM KrakenAudioDaemon.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningDaemon();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningDaemon();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'KrakenAudioDaemon');
  end;
end;
