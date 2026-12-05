; Mister Download Manager — Windows installer (Inno Setup 6).
; Dibangun di CI: iscc windows/installer.iss
; Hasil: windows/installer-out/MisterDownloadManager-Windows-Setup.exe

#define MyAppName "Mister Download Manager"
#define MyAppVersion "0.1.0"
#define MyAppPublisher "Bang Mujer"
#define MyAppExeName "misterdownloadmanager.exe"

[Setup]
AppId={{8F3A1C42-7B5D-4E91-A6C2-1D9F4B7E3A05}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir={#SourcePath}\installer-out
OutputBaseFilename=MisterDownloadManager-Windows-Setup
Compression=lzma
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "indonesian"; MessagesFile: "compiler:Languages\Indonesian.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\build\windows\x64\runner\Release\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}"; Flags: nowait postinstall skipifsilent
