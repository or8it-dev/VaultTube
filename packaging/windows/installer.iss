; Inno Setup script. The release workflow sets VT_VERSION and VT_PUBLISH (the published win-x64 folder).
#define AppVersion GetEnv("VT_VERSION")
#define PublishDir GetEnv("VT_PUBLISH")

[Setup]
AppId={{B6D1A0C2-5E8F-4B3A-9A71-3C2F0D6E4A11}
AppName=VaultTube
AppVersion={#AppVersion}
AppPublisher=or8it-dev
DefaultDirName={autopf}\VaultTube
DefaultGroupName=VaultTube
DisableProgramGroupPage=yes
OutputDir=..\..\artifacts
OutputBaseFilename=VaultTube-{#AppVersion}-win-x64-setup
SetupIconFile=vaulttube.ico
UninstallDisplayIcon={app}\VaultTube.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Per-user install by default, so in-app updates never need an administrator prompt.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=yes

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion createallsubdirs

[Icons]
Name: "{autoprograms}\VaultTube"; Filename: "{app}\VaultTube.exe"
Name: "{autodesktop}\VaultTube"; Filename: "{app}\VaultTube.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Run]
Filename: "{app}\VaultTube.exe"; Description: "Start VaultTube"; Flags: nowait postinstall skipifsilent
