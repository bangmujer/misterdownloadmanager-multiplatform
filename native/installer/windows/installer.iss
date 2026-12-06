; Mister Download Manager — Windows installer (Inno Setup 6).
; Native WPF app (v0.4.0): packages the self-contained dotnet publish
; output of Mdm.Windows (CefSharp + CEF runtime included).
;
; Dibangun di CI: iscc native/installer/windows/installer.iss /DMyAppVersion=<ver>
;   (versi dibaca dari file VERSION di root repo; tanpa /D, pakai default di bawah)
; Hasil: native/installer/windows/installer-out/MisterDownloadManager-Windows-Setup.exe
;
; AppId dipertahankan dari installer Flutter (v0.3.0) supaya installer
; native meng-upgrade instalasi Flutter lama, bukan instalasi kedua.

#ifndef MyAppVersion
#define MyAppVersion "0.4.0"
#endif
#define MyAppName "Mister Download Manager"
#define MyAppPublisher "Bang Mujer"
#define MyAppExeName "MisterDownloadManager.exe"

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

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\..\..\publish-windows-native\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
