; Inno Setup script for OpenSkyPlus (BepInEx / Unity Doorstop plugin)
; Build the payload into "payload\" first (see Installer\build_installer.ps1),
; then compile with:  ISCC.exe OpenSkyPlus.iss

#define MyAppName "OpenSkyPlus"
#define MyAppVersion "1.1.5"
#define MyAppPublisher "OpenSkyPlus"
#define MyAppURL "https://github.com/OpenSkyPlus/OpenSkyPlus"

[Setup]
AppId={{D3F2A1B0-5C4E-4F6A-8B9C-1E2D3F4A5B6C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
VersionInfoVersion={#MyAppVersion}
VersionInfoDescription={#MyAppName} Setup
; The "launch monitor folder" is auto-detected at startup (GetDefaultDir) and can
; be changed on the Select Destination Location page.
DefaultDirName={code:GetDefaultDir}
DisableDirPage=no
DisableProgramGroupPage=yes
LicenseFile=license.txt
OutputDir=Output
OutputBaseFilename={#MyAppName}_{#MyAppVersion}_x64_Setup
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
UninstallDisplayName={#MyAppName} {#MyAppVersion}
UninstallDisplayIcon={app}\winhttp.dll

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
SelectDirDesc=Setup will install OpenSkyPlus and BepInEx into the folder below.%n%nPlease select the folder where your launch monitor software is installed (the folder that contains its main .exe).
SelectDirLabel3=Setup will install OpenSkyPlus into the following folder. This must be the folder that contains your launch monitor software's main .exe.
SelectDirBrowseLabel=Click Next to continue, or click Browse to select your launch monitor software folder.

[Tasks]
Name: "removeoldplugins"; Description: "Remove existing BepInEx plugins to avoid conflicts (recommended)"; GroupDescription: "Cleanup:"; Flags: checkedonce

[InstallDelete]
; Removes previously installed plugins (including old OpenSkyPlus copies) so the
; new files are cleanly deployed. Runs before [Files] is processed.
Type: filesandordirs; Name: "{app}\BepInEx\plugins"; Tasks: removeoldplugins

[Files]
Source: "payload\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Run]
; BepInEx needs to write logs/cache/config inside its own folder; grant Users modify.
Filename: "{sys}\icacls.exe"; Parameters: """{app}\BepInEx"" /q /c /t /grant *S-1-5-32-545:(OI)(CI)M"; StatusMsg: "Configuring folder permissions..."; Flags: runhidden

[UninstallDelete]
; Remove runtime-generated files (settings, logs, caches) left inside the plugin folder.
Type: filesandordirs; Name: "{app}\BepInEx\plugins\{#MyAppName}"

[Code]
{ Returns True if Dir contains a Unity managed folder (*_Data\Managed\Assembly-CSharp.dll). }
function DirHasUnityManaged(const Dir: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(Dir + '\*_Data', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          if FileExists(Dir + '\' + FindRec.Name + '\Managed\Assembly-CSharp.dll') then
          begin
            Result := True;
            Exit;
          end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

{ Scans Program Files / Program Files (x86) one level deep for a Unity app folder. }
function FindLaunchMonitorDir(): String;
var
  Roots: array[0..1] of String;
  FindRec: TFindRec;
  I: Integer;
  Candidate: String;
begin
  Result := '';
  Roots[0] := ExpandConstant('{commonpf}');
  Roots[1] := ExpandConstant('{commonpf32}');
  for I := 0 to 1 do
  begin
    if not DirExists(Roots[I]) then
      Continue;
    if FindFirst(Roots[I] + '\*', FindRec) then
    begin
      try
        repeat
          if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          begin
            Candidate := Roots[I] + '\' + FindRec.Name;
            if DirHasUnityManaged(Candidate) then
            begin
              Result := Candidate;
              Exit;
            end;
          end;
        until not FindNext(FindRec);
      finally
        FindClose(FindRec);
      end;
    end;
  end;
end;

function GetDefaultDir(Param: String): String;
var
  Found: String;
begin
  Found := FindLaunchMonitorDir();
  if Found <> '' then
    Result := Found
  else
    Result := ExpandConstant('{commonpf}');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  { Only validate the folder during interactive installs, so silent installs
    (with /DIR=) are never blocked. }
  if (CurPageID = wpSelectDir) and (not WizardSilent) then
  begin
    if not DirExists(WizardDirValue) then
    begin
      if MsgBox('The folder does not exist and will be created:' + #13#10 +
                WizardDirValue + #13#10#13#10 +
                'Make sure this is the folder that contains your launch monitor software.' + #13#10 +
                'Continue?', mbConfirmation, MB_YESNO) = IDNO then
        Result := False;
    end
    else if not DirHasUnityManaged(WizardDirValue) then
    begin
      if MsgBox('This folder does not look like a Unity-based launch monitor installation' + #13#10 +
                '(no *_Data\Managed\Assembly-CSharp.dll was found here).' + #13#10#13#10 +
                'Make sure this is the folder that contains your launch monitor software.' + #13#10 +
                'Do you want to install here anyway?', mbConfirmation, MB_YESNO) = IDNO then
        Result := False;
    end;
  end;
end;
