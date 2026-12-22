#ifndef MyAppVersion
  #define MyAppVersion "1.3.2"
#endif

#define MyAppName "VeloGet"
#define MyAppPublisher "VeloGet Open Source"
#define MyAppURL "https://github.com/OTK-98/veloget"
#define MyAppExeName "DownloadManager.Desktop.exe"

[Setup]
AppId={{9A7E4B6C-5D21-4E93-B71F-82A4F0C3E912}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\release-assets
OutputBaseFilename=VeloGet-Setup
SetupIconFile=..\src\DownloadManager.Desktop\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
FinishedLabel=Setup has finished installing [name] on your computer.%n%nRestart Chrome, Edge, or Brave to activate the VeloGet browser extension automatically.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart"; Description: "Start VeloGet automatically when Windows starts"; GroupDescription: "Integration:"
Name: "browserext"; Description: "Automatically install and connect browser extension (Chrome, Edge, Brave, Vivaldi)"; GroupDescription: "Integration:"

[Files]
Source: "..\release-stage\VeloGet\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "VeloGet"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-browser"; Flags: runhidden waituntilterminated; Tasks: browserext
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
Filename: "https://chromewebstore.google.com/detail/jnfcbjbkhhmcfjiolgpiecpgkfigdgjg"; Description: "Open VeloGet Extension on Chrome Web Store (if you prefer not to restart Chrome)"; Flags: shellexec postinstall skipifsilent unchecked

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister-browser"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterVeloGetBrowser"

[Code]
procedure StopRunningProcesses();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM DownloadManager.Desktop.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/F /IM DownloadManager.Bridge.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningProcesses();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningProcesses();
  Result := True;
end;
