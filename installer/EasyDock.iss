; EasyDock - Inno Setup 7 installer
; IMPORTANT: NEVER change AppId between releases. It is the stable identity
; used by Windows for upgrades/uninstall and is also copied in APPID.txt.
; Keep this file UTF-8 with BOM so the Chinese wizard text is read correctly.

#define MyAppName "EasyDock"
#define MyAppVersion "1.0.2-beta"
#define MyAppPublisher "EasyDock"
#define MyAppExeName "EasyDock.exe"

[Setup]
; Stable AppId (leading "{{" makes the first brace literal for Inno Setup).
AppId={{C425BAF5-2FAC-4E0E-B77B-1D7169D19803}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\EasyDock
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
; The user must be able to pick the install location, including on upgrades.
DisableDirPage=no
UsePreviousAppDir=yes
AllowNoIcons=yes
; Per-user install: no elevation, and the app runs at normal Medium integrity.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=EasyDock-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic windows11
SetupLogging=yes
CloseApplications=yes
RestartApplications=no
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoVersion=1.0.2.0
VersionInfoTextVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion=1.0.2.0
VersionInfoProductTextVersion={#MyAppVersion}
VersionInfoDescription=EasyDock Setup
VersionInfoCompany={#MyAppPublisher}
VersionInfoOriginalFileName=EasyDock-Setup-{#MyAppVersion}.exe

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
; Never ship runtime data or the workspace config with the app.
Source: "..\dist\app\*"; DestDir: "{app}"; Excludes: "data\*,icon-cache\*,state.json*,config.json,easydock.log*,*.tmp,*.corrupt"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"

[Run]
; Both choices appear as checkboxes on the Finished page.
Filename: "{app}\{#MyAppExeName}"; Description: "立即启动 EasyDock"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Parameters: "--enable-autostart"; Description: "开机自启 EasyDock（登录后后台启动）"; Flags: nowait postinstall runhidden skipifsilent unchecked

[UninstallRun]
; Remove only our own HKCU Run value; leave AppData settings/config untouched.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v ""EasyDock"" /f"; Flags: runhidden; RunOnceId: "RemoveEasyDockStartup"
