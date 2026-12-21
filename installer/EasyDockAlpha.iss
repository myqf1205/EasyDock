; EasyDock Alpha - Inno Setup 7 installer
; IMPORTANT: NEVER change AppId between releases. It is the stable identity
; used by Windows for upgrades/uninstall and is also copied in APPID.txt.
; Keep this file UTF-8 with BOM so the Chinese wizard text is read correctly.

#define MyAppName "EasyDock Alpha"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "EasyDock Alpha"
#define MyAppExeName "EasyDock.Alpha.exe"

[Setup]
; Stable AppId (leading "{{" makes the first brace literal for Inno Setup).
AppId={{C425BAF5-2FAC-4E0E-B77B-1D7169D19803}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\EasyDock Alpha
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
OutputBaseFilename=EasyDock.Alpha-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic windows11
SetupLogging=yes
CloseApplications=yes
RestartApplications=no
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoVersion=1.0.0.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoDescription=EasyDock Alpha Setup
VersionInfoCompany={#MyAppPublisher}
VersionInfoOriginalFileName=EasyDock.Alpha-Setup-{#MyAppVersion}.exe

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
; Never ship runtime data or the workspace config with the app.
Source: "..\dist\Alpha\*"; DestDir: "{app}"; Excludes: "data\*,icon-cache\*,state.json*,config.json,easydock-alpha.log*,*.tmp,*.corrupt"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"

[Run]
; Both choices appear as checkboxes on the Finished page.
Filename: "{app}\{#MyAppExeName}"; Description: "立即启动 EasyDock Alpha"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Parameters: "--enable-autostart"; Description: "开机自启 EasyDock Alpha（登录后后台启动）"; Flags: nowait postinstall runhidden skipifsilent unchecked

[UninstallRun]
; Remove only our own HKCU Run value; leave AppData settings/config untouched.
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v ""EasyDock Alpha"" /f"; Flags: runhidden; RunOnceId: "RemoveEasyDockAlphaStartup"
