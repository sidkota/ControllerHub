#ifndef MyAppVersion
  #define MyAppVersion "0.9.0"
#endif

#ifndef PublishDir
  #define PublishDir "..\publish\win-x64"
#endif

[Setup]
AppId={{8F64D4A2-3B9C-4E19-B78F-52F8D8B2A190}
AppName=Controller Hub
AppVersion={#MyAppVersion}
AppVerName=Controller Hub v{#MyAppVersion}
AppPublisher=sidkota
AppPublisherURL=https://github.com/sidkota/ControllerHub
AppSupportURL=https://github.com/sidkota/ControllerHub/issues
AppUpdatesURL=https://github.com/sidkota/ControllerHub/releases
DefaultDirName={autopf}\Controller Hub
DefaultGroupName=Controller Hub
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename=ControllerHub-{#MyAppVersion}-Setup
SetupIconFile=..\Resources\Icons\logo_black.ico
UninstallDisplayIcon={app}\ControllerHub.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Controller Hub"; Filename: "{app}\ControllerHub.exe"
Name: "{group}\Uninstall Controller Hub"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Controller Hub"; Filename: "{app}\ControllerHub.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ControllerHub.exe"; Description: "{cm:LaunchProgram,Controller Hub}"; Flags: nowait postinstall skipifsilent
