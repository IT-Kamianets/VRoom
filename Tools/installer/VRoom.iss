; Windows installer for VRoom. See RELEASING.md.
; Build the game first (Builds/Windows/VRoom.exe), then from the repo root:
;   ISCC.exe /DAppVersion=0.1.0 Tools/installer/VRoom.iss
; The setup file is written to Builds/Installer/VRoom-Setup.exe. Never rename it:
; the website downloads releases/latest/download/VRoom-Setup.exe.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#define AppName "VRoom"
#define AppPublisher "IT Kamianets"
#define AppUrl "https://vroom.itkamianets.com"
#define AppExe "VRoom.exe"

[Setup]
AppId={{7C1B6E44-3D5A-4F0B-9B7D-2A8E5C4F91D3}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\..\Builds\Installer
OutputBaseFilename=VRoom-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=VRoom.ico
LicenseFile=..\..\LICENSE
; An update runs this file again: the same AppId replaces the old install in place.
; force: a second open VRoom does not close when Windows asks it to, and the update stopped with an error.
CloseApplications=force
RestartApplications=no
UsePreviousTasks=yes
UsePreviousLanguage=yes

[Languages]
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\..\Builds\Windows\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; \
    Excludes: "*_BurstDebugInformation_DoNotShip*,*_BackUpThisFolder_ButDontShipItWithYourGame*"

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; A silent update has no finish page, so start the game again here (as the user, not as the administrator).
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: StartsAgain

[Code]
{ VRoom 0.1.43 and later update themselves when they are closed: they start this file with /VERYSILENT /QUIETUPDATE=1.
  Then nothing is shown, the game is not started again, and a VRoom that is open is never closed. }
function QuietUpdate: Boolean;
begin
  Result := ExpandConstant('{param:QUIETUPDATE|0}') = '1';
end;

function StartsAgain: Boolean;
begin
  Result := WizardSilent and not QuietUpdate;
end;

{ Windows does not let anyone write to the file of a program that is running. }
function InUse(const Name: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if not FileExists(ExpandConstant('{app}\') + Name) then Exit;
  try
    Stream := TFileStream.Create(ExpandConstant('{app}\') + Name, fmOpenReadWrite or fmShareExclusive);
    Stream.Free;
  except
    Result := True;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Waited: Integer;
begin
  Result := '';
  if not QuietUpdate then Exit;
  Waited := 0;
  while InUse('{#AppExe}') or InUse('UnityPlayer.dll') or InUse('UnityCrashHandler64.exe') do
  begin
    if Waited >= 60000 then
    begin
      Result := 'VRoom is open.';   { opened again meanwhile: the update goes after the next closing }
      Exit;
    end;
    Sleep(250);
    Waited := Waited + 250;
  end;
end;
