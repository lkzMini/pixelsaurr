; The Windows installer: for the current user, without administrator rights. Made with ".\build.ps1 installer".
; Only the files that came in the package are ever removed: projects, recordings and settings stay.
; The program goes to %LOCALAPPDATA%\Programs\Pixelsaurr, apart from %LOCALAPPDATA%\Pixelsaurr, which has the user's data.
#ifndef Version
  #error Use build.ps1, which says the version.
#endif

[Setup]
AppId={{E08D49D0-4E9E-4785-AE07-BAE64C2000BE}
AppName=Pixelsaurr
AppVersion={#Version}
AppVerName=Pixelsaurr {#Version}
AppPublisher=Pixelsaurr
VersionInfoVersion={#Version}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Pixelsaurr
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; The program holds this while it is open, so that it is closed by its user, who may have something to save.
AppMutex=Pixelsaurr.Running
CloseApplications=no
ChangesAssociations=yes
SetupIconFile=..\..\src\Pixelsaurr.App\Assets\pixelsaurr.ico
UninstallDisplayIcon={app}\pixelsaurr.exe
UninstallDisplayName=Pixelsaurr
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\..\dist
OutputBaseFilename=Pixelsaurr-{#Version}-win-x64-setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Messages]
en.ConfirmUninstall=Do you want to remove %1?%n%nYour projects, recordings and settings are not deleted.
es.ConfirmUninstall=¿Querés quitar %1?%n%nTus proyectos, grabaciones y ajustes no se borran.

[CustomMessages]
en.Associate=Open Pixelsaurr projects (.pixelsaurr and .lienzo) with a double click
es.Associate=Abrir los proyectos de Pixelsaurr (.pixelsaurr y .lienzo) con doble clic
en.Project=Pixelsaurr project
es.Project=Proyecto de Pixelsaurr

[Tasks]
Name: "associate"; Description: "{cm:Associate}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "..\..\dist\win-x64\Pixelsaurr\*"; DestDir: "{app}"; Excludes: "\README.txt"; Flags: ignoreversion recursesubdirs
Source: "..\..\dist\win-x64\files.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Pixelsaurr"; Filename: "{app}\pixelsaurr.exe"
Name: "{autodesktop}\Pixelsaurr"; Filename: "{app}\pixelsaurr.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Classes\Pixelsaurr.Project"; ValueType: string; ValueData: "{cm:Project}"; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\Pixelsaurr.Project\DefaultIcon"; ValueType: string; ValueData: "{app}\pixelsaurr.exe,0"; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\Pixelsaurr.Project\shell\open\command"; ValueType: string; ValueData: """{app}\pixelsaurr.exe"" ""%1"""; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\.pixelsaurr"; ValueType: string; ValueData: "Pixelsaurr.Project"; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\.pixelsaurr\OpenWithProgids"; ValueType: string; ValueName: "Pixelsaurr.Project"; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\.lienzo"; ValueType: string; ValueData: "Pixelsaurr.Project"; Tasks: associate
Root: HKCU; Subkey: "Software\Classes\.lienzo\OpenWithProgids"; ValueType: string; ValueName: "Pixelsaurr.Project"; Tasks: associate

[Run]
Filename: "{app}\pixelsaurr.exe"; Description: "{cm:LaunchProgram,Pixelsaurr}"; Flags: nowait postinstall skipifsilent

[Code]
const
  Classes = 'Software\Classes\';
  ProjectType = 'Pixelsaurr.Project';

var
  FilesBefore: TStringList;

{ What only this program wrote: a file type that something else took over is left alone. }
procedure RemoveAssociation(Extension: String);
var
  Current: String;
begin
  if RegQueryStringValue(HKCU, Classes + Extension, '', Current) and (Current = ProjectType) then
    RegDeleteValue(HKCU, Classes + Extension, '');
  RegDeleteValue(HKCU, Classes + Extension + '\OpenWithProgids', ProjectType);
  RegDeleteKeyIfEmpty(HKCU, Classes + Extension + '\OpenWithProgids');
  RegDeleteKeyIfEmpty(HKCU, Classes + Extension);
end;

procedure RemoveAssociations;
begin
  RemoveAssociation('.pixelsaurr');
  RemoveAssociation('.lienzo');
  RegDeleteKeyIncludingSubkeys(HKCU, Classes + ProjectType);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  FilesBefore := TStringList.Create;
  if FileExists(ExpandConstant('{app}\files.txt')) then
    FilesBefore.LoadFromFile(ExpandConstant('{app}\files.txt'));
  Result := '';
end;

{ Files that the previous version had and this one does not. }
procedure RemoveLeftovers;
var
  FilesNow: TStringList;
  Name: String;
  I: Integer;
begin
  FilesNow := TStringList.Create;
  try
    FilesNow.LoadFromFile(ExpandConstant('{app}\files.txt'));
    for I := 0 to FilesBefore.Count - 1 do
    begin
      Name := Trim(FilesBefore[I]);
      if (Name <> '') and (FilesNow.IndexOf(Name) < 0) and (Pos('..', Name) = 0) and (Pos(':', Name) = 0) then
      begin
        DeleteFile(ExpandConstant('{app}\') + Name);
        RemoveDir(ExtractFileDir(ExpandConstant('{app}\') + Name));
      end;
    end;
  finally
    FilesNow.Free;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    RemoveLeftovers;
    if not WizardIsTaskSelected('associate') then
      RemoveAssociations;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RemoveAssociations;
end;
