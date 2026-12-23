#define AppName "wStreamAudio"
#ifndef AppVersion
#define AppVersion "0.3.0"
#endif
#ifndef SourceDir
#define SourceDir "..\artifacts\release\wStreamAudio"
#endif
#ifndef OutputDir
#define OutputDir "..\artifacts\installer"
#endif

[Setup]
AppId={{A289F143-2BA9-4E84-9ADE-D62EE17B8522}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=mQorva
AppPublisherURL=https://github.com/mQorva/wStreamAudio
AppSupportURL=https://github.com/mQorva/wStreamAudio/issues
AppUpdatesURL=https://github.com/mQorva/wStreamAudio/releases
DefaultDirName={localappdata}\Programs\wStreamAudio
DefaultGroupName=wStreamAudio
DisableDirPage=yes
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=wStreamAudio-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
SetupIconFile=..\src\wStreamAudio\Assets\App.ico
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\wStreamAudio.exe
CloseApplications=yes
CloseApplicationsFilter=wStreamAudio.exe
RestartApplications=no
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany=mQorva
VersionInfoDescription=wStreamAudio Installer
VersionInfoProductName=wStreamAudio
VersionInfoProductVersion={#AppVersion}

[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "Desktop-Verknüpfung erstellen"; GroupDescription: "Zusätzliche Verknüpfungen:"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Prerequisites.ps1"; DestDir: "{tmp}"; Flags: deleteafterinstall

[Icons]
Name: "{group}\wStreamAudio"; Filename: "{app}\wStreamAudio.exe"; WorkingDir: "{app}"; IconFilename: "{app}\wStreamAudio.exe"
Name: "{autodesktop}\wStreamAudio"; Filename: "{app}\wStreamAudio.exe"; WorkingDir: "{app}"; IconFilename: "{app}\wStreamAudio.exe"; Tasks: desktopicon

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{tmp}\Prerequisites.ps1"" -DotNetDesktopRuntimeVersion ""10.0.7"""; StatusMsg: "Voraussetzungen werden geprüft ..."; Flags: runhidden waituntilterminated
Filename: "{app}\wStreamAudio.exe"; Description: "wStreamAudio starten"; Flags: nowait postinstall skipifsilent
Filename: "{app}\wStreamAudio.exe"; WorkingDir: "{app}"; Flags: nowait; Check: IsUpdate

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Get-Process -Name 'wStreamAudio' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue"""; Flags: runhidden; RunOnceId: "StopWStreamAudio"
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'wStreamAudio' -ErrorAction SilentlyContinue"""; Flags: runhidden; RunOnceId: "RemoveWStreamAudioAutostart"

[Code]
var
  UpdateWaitDone, UpdateFilesInstalled: Boolean;

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

// Beim Update beendet sich die App selbst und räumt dabei auf; das Setup wartet nur auf ihr Prozessende.
function WaitForUpdatedApp: Boolean;
var
  ProcessId: String;
  ResultCode: Integer;
begin
  ProcessId := IntToStr(StrToIntDef(ExpandConstant('{param:UPDATEPID|0}'), 0));
  Result := Exec('powershell.exe',
    '-NoProfile -NonInteractive -Command "try { Wait-Process -Id ' + ProcessId +
    ' -Timeout 60 -ErrorAction Stop } catch { if (Get-Process -Id ' + ProcessId +
    ' -ErrorAction SilentlyContinue) { exit 1 } }; exit 0"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    UpdateFilesInstalled := True;
end;

// Bricht das Update nach dem Beenden der App ab, startet die bisherige Fassung wieder.
procedure DeinitializeSetup;
var
  ResultCode: Integer;
begin
  if IsUpdate and UpdateWaitDone and not UpdateFilesInstalled then
    Exec(ExpandConstant('{app}\wStreamAudio.exe'), '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, ResultCode);
end;

function StopWStreamAudioBeforeInstall(): Boolean;
var
  ResultCode: Integer;
begin
  Exec(
    'powershell.exe',
    '-NoProfile -ExecutionPolicy Bypass -Command "Get-Process -Name ''wStreamAudio'' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue"',
    '',
    SW_HIDE,
    ewWaitUntilTerminated,
    ResultCode);

  Result := True;
end;

// Liefert die erste Datei, die ein anderes Programm gesperrt hält.
function FindLockedFile(const Folder: String): String;
var
  Entry: TFindRec;
  Stream: TFileStream;
begin
  Result := '';
  if not FindFirst(Folder + '\*', Entry) then
    Exit;
  try
    repeat
      if Entry.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
      begin
        if (Entry.Name <> '.') and (Entry.Name <> '..') then
          Result := FindLockedFile(Folder + '\' + Entry.Name);
      end
      else
      try
        Stream := TFileStream.Create(Folder + '\' + Entry.Name, fmOpenReadWrite or fmShareExclusive);
        Stream.Free;
      except
        Result := Folder + '\' + Entry.Name;
      end;
    until (Result <> '') or not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

// Vor dem ersten Ersetzen prüfen: Ein Abbruch mittendrin ließe alte und neue Dateien gemischt zurück.
function WaitForUnlockedFiles: String;
var
  Attempt: Integer;
begin
  for Attempt := 1 to 10 do
  begin
    Result := FindLockedFile(ExpandConstant('{app}'));
    if Result = '' then
      Exit;
    Sleep(1000);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  LockedFile: String;
begin
  if IsUpdate then
  begin
    UpdateWaitDone := WaitForUpdatedApp;
    if UpdateWaitDone then
    begin
      LockedFile := WaitForUnlockedFiles;
      if LockedFile = '' then
        Result := ''
      else
        Result := 'Eine Datei wird noch verwendet: ' + LockedFile + #13#10 + 'Bitte das Update erneut starten.';
    end
    else
      Result := 'wStreamAudio wurde nicht beendet. Bitte das Update erneut starten.';
    Exit;
  end;
  StopWStreamAudioBeforeInstall();
  Result := '';
end;
