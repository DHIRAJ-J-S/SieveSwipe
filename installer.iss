; Build: ISCC /DAppVersion=1.1.0 installer.iss  (after publishing to artifacts\publish)
#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif

[Setup]
AppId={{6F0B8E57-7C1D-4B7E-9F0B-3A5D2C8E41D6}
AppName=SieveSwipe
AppVersion={#AppVersion}
AppPublisher=Dhiraj J S
DefaultDirName={autopf}\SieveSwipe
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=LICENSE
SetupIconFile=src\SieveSwipe\Assets\SieveSwipe.ico
UninstallDisplayIcon={app}\SieveSwipe.exe
OutputDir=artifacts
OutputBaseFilename=SieveSwipe-Setup-{#AppVersion}-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "artifacts\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\SieveSwipe"; Filename: "{app}\SieveSwipe.exe"
Name: "{autodesktop}\SieveSwipe"; Filename: "{app}\SieveSwipe.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SieveSwipe.exe"; Description: "{cm:LaunchProgram,SieveSwipe}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\SieveSwipe"
