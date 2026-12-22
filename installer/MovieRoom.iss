; Inno Setup for MovieRoom.
; At the start it asks: install only for me (no administrator, in %LOCALAPPDATA%\Programs, the default)
; or for all users (administrator, in Program Files). Command line: /CURRENTUSER or /ALLUSERS.
; The app updates itself by replacing its files in this folder (it downloads the portable release file
; by its exact name, never the Setup), so in an all-users install the folder is made writable for users.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\app"
#endif

[Setup]
AppId={{6E8442F9-AD6E-5EBE-A3D7-F047076BE3D1}
AppName=MovieRoom
AppVersion={#AppVersion}
AppVerName=MovieRoom {#AppVersion}
AppPublisher=polemarxos
AppPublisherURL=https://polemarxos.github.io/app/movieroom/
AppSupportURL=https://github.com/polemarxos/MovieRoom/issues
DefaultDirName={autopf}\MovieRoom
DefaultGroupName=MovieRoom
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
OutputDir=..\dist
OutputBaseFilename=MovieRoom-Setup-{#AppVersion}
SetupIconFile=..\MovieRoom\app.ico
UninstallDisplayIcon={app}\MovieRoom.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no

[Languages]
#if FileExists(CompilerPath + "Languages\Unofficial\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Unofficial\Greek.isl"
#elif FileExists(CompilerPath + "Languages\Greek.isl")
Name: "greek"; MessagesFile: "compiler:Languages\Greek.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Dirs]
; Self-update writes here, also in an all-users install.
Name: "{app}"; Permissions: users-modify

[Files]
Source: "{#SourceDir}\MovieRoom.exe"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
; Files the app made itself (update leftovers, downloaded tools, settings, logs)
Type: files; Name: "{app}\MovieRoom*.old*"
Type: files; Name: "{app}\*.old.exe"
Type: filesandordirs; Name: "{app}\tools"

[Icons]
Name: "{group}\MovieRoom"; Filename: "{app}\MovieRoom.exe"
Name: "{group}\{cm:UninstallProgram,MovieRoom}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\MovieRoom"; Filename: "{app}\MovieRoom.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MovieRoom.exe"; Description: "{cm:LaunchProgram,MovieRoom}"; Flags: nowait postinstall skipifsilent shellexec
