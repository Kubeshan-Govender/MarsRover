; Inno Setup script for Resilliance the Rover (Windows x64).
; 1. In Unity: Resilliance > Build Windows Release (writes Builds\Windows).
; 2. Compile:  "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" Installer\Resilliance.iss
; The installer is written to Builds\Installer.

#define AppName "Resilliance the Rover"
#define AppVersion "1.1.0"
#define AppExe "Resilliance the Rover.exe"
#define BuildDir "..\Builds\Windows"

[Setup]
; Keep this AppId fixed across versions so updates replace the old install.
AppId={{6F1B7C2E-4A3D-4E8B-9C51-2D7A9E0B4F61}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Installs for the current user by default (no admin prompt); the user can choose all users.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\Builds\Installer
OutputBaseFilename=Resilliance-the-Rover-Setup-{#AppVersion}
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=Resilliance.ico

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#BuildDir}\*"; DestDir: "{app}"; Excludes: "*_DoNotShip,*_ButDontShipItWithYourGame"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
