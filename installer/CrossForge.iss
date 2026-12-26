; CrossForge Windows Installer Script (Inno Setup 6)
#define MyAppName "CrossForge"
#define MyAppVersion "1.2.0"
#define MyAppPublisher "CrossForge"
#define MyAppExeName "CrossForge.App.exe"

[Setup]
AppId={{8C9B7F1E-3B7D-4E56-B9D4-73E5F9B71201}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion=1.2.0.0
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
SetupIconFile=..\src\CrossForge.App\Assets\CrossForge.ico
WizardImageFile=Assets\WizardBanner.bmp
WizardSmallImageFile=Assets\WizardSmall.bmp
WizardImageStretch=yes
UninstallDisplayIcon={app}\CrossForge.ico
OutputDir=..\Release\Installer
OutputBaseFilename=CrossForge-Setup-v1.2.0
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
CloseApplicationsFilter=CrossForge.App.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\Release\Portable\CrossForge-Portable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\src\CrossForge.App\Assets\CrossForge.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\CrossForge.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\CrossForge.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#MyAppExeName}"; Flags: nowait postinstall; Check: ShouldRelaunchAfterSilentUpdate

[Code]
function ShouldRelaunchAfterSilentUpdate: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), '/RELAUNCH') = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;
