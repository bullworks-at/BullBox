; BullBox-Setup.exe - Installer für BullBox (Inno Setup 6.4 oder neuer), ohne Admin-Rechte.
;
;   Programm:  %LocalAppData%\Programs\BullBox   (BullBox.exe und, falls .NET 10 fehlt, der Unterordner dotnet)
;   Daten:     %AppData%\BullBox                 (settings.json), Entwürfe liegen dort, wo man sie speichert
;
; Das Setup enthält BullBox. Fehlt die .NET 10 Desktop Runtime, lädt dotnet-laden.ps1 sie von Microsoft.
; Ein erneuter Start aktualisiert BullBox. Der Update-Knopf in BullBox startet dieses Setup mit /SILENT.
;
; Bauen macht .github/workflows/release.yml bei jedem Release:
;   dotnet publish BullBox.csproj -c Release -r win-x64 --self-contained false -o publish\setup
;   ISCC.exe /DAppVersion=1.2.3 installer\BullBox-Setup.iss      -> installer\Output\BullBox-Setup.exe

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define RepoUrl "https://github.com/bullworks-at/BullBox"
; Gleicher Name wie in App.xaml.cs
#define RunningMutex "BullBox-bullworks-at"

[Setup]
; AppId nie ändern, daran erkennt Windows eine vorhandene Installation
AppId={{B0A7C1D4-5E3F-4B8A-9C26-7F1E84D3A562}
AppName=BullBox
AppVersion={#AppVersion}
AppVerName=BullBox {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=bullworks-at
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
; {autopf} ist ohne Admin-Rechte %LocalAppData%\Programs
PrivilegesRequired=lowest
DefaultDirName={autopf}\BullBox
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=BullBox-Setup
SetupIconFile=..\Assets\BullBox.ico
UninstallDisplayIcon={app}\BullBox.exe
UninstallDisplayName=BullBox
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Ein offenes BullBox schließt nur der Benutzer selbst (ungespeicherte Entwürfe), siehe BullBoxClosed
CloseApplications=no
RestartApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
de.NetTitle=.NET 10 wird eingerichtet
en.NetTitle=Setting up .NET 10
de.NetText=BullBox braucht die .NET 10 Desktop Runtime. Sie wird einmalig von Microsoft geladen (etwa 90 MB) ...
en.NetText=BullBox needs the .NET 10 Desktop Runtime. It is downloaded once from Microsoft (about 90 MB) ...
de.NetFailed=.NET 10 konnte nicht geladen werden:%n%n%1%n%nBitte die Internetverbindung prüfen und das Setup noch einmal starten.
en.NetFailed=.NET 10 could not be downloaded:%n%n%1%n%nPlease check your internet connection and run the setup again.
de.StillOpen=BullBox ist noch offen. Bitte dort speichern und schließen, dann auf „Wiederholen“ klicken.
en.StillOpen=BullBox is still open. Please save your work, close it and click “Retry”.
de.RemoveData=Sollen auch deine Voreinstellungen gelöscht werden?%n%n%1%n%nGespeicherte Entwürfe bleiben in jedem Fall erhalten.
en.RemoveData=Also delete your presets?%n%n%1%n%nSaved designs are kept in any case.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish\setup\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "dotnet-laden.ps1"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\BullBox"; Filename: "{app}\BullBox.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\BullBox"; Filename: "{app}\BullBox.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\BullBox.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,BullBox}"; Flags: postinstall nowait skipifsilent
; Nach einem Update aus BullBox heraus gleich wieder starten
Filename: "{app}\BullBox.exe"; WorkingDir: "{app}"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
; Von dotnet-laden.ps1 angelegt, Inno Setup kennt diese Dateien nicht
Type: filesandordirs; Name: "{app}\dotnet"

[Code]
{ Wartet kurz (nach dem Update-Knopf schließt sich BullBox gerade) und fragt dann nach. False = Abbrechen }
function BullBoxClosed: Boolean;
var
  I: Integer;
begin
  Result := True;
  while True do
  begin
    for I := 1 to 50 do
    begin
      if not CheckForMutexes('{#RunningMutex}') then
      begin
        if I > 1 then Sleep(1000);   { Windows gibt die EXE erst kurz danach frei }
        Exit;
      end;
      Sleep(200);
    end;
    if SuppressibleMsgBox(CustomMessage('StillOpen'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDCANCEL then
    begin
      Result := False;
      Exit;
    end;
  end;
end;

function InitializeSetup: Boolean;
begin
  Result := BullBoxClosed;
end;

function InitializeUninstall: Boolean;
begin
  Result := BullBoxClosed;
end;

{ Ist im angegebenen .NET-Ordner eine Desktop Runtime 10? }
function HasDesktopRuntime(const Root: String): Boolean;
var
  Find: TFindRec;
begin
  Result := FindFirst(Root + '\shared\Microsoft.WindowsDesktop.App\10.*', Find);
  if Result then FindClose(Find);
end;

{ Fehlt .NET 10, eine eigene Laufzeit nach <Programmordner>\dotnet laden. Liefert '' oder die Fehlermeldung. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Page: TOutputMarqueeProgressWizardPage;
  Target, DoneFile: String;
  Lines: TArrayOfString;
  ResultCode: Integer;
begin
  Result := '';
  Target := ExpandConstant('{app}\dotnet');
  if HasDesktopRuntime(ExpandConstant('{commonpf64}\dotnet')) or HasDesktopRuntime(Target) then Exit;

  ExtractTemporaryFile('dotnet-laden.ps1');
  DoneFile := ExpandConstant('{tmp}\fertig.txt');
  Page := CreateOutputMarqueeProgressPage(CustomMessage('NetTitle'), '');
  Page.SetText(CustomMessage('NetText'), '');
  Page.Show;
  try
    if not Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\dotnet-laden.ps1') +
                '" -Ziel "' + Target + '" -Fertig "' + DoneFile + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      Result := SysErrorMessage(ResultCode);
  finally
    Page.Hide;
  end;

  if (Result = '') and not HasDesktopRuntime(Target) then
  begin
    if LoadStringsFromFile(DoneFile, Lines) and (GetArrayLength(Lines) > 0) then Result := Lines[0];
    if Result = '' then Result := 'PowerShell ' + IntToStr(ResultCode);
  end;
  if Result <> '' then Result := FmtMessage(CustomMessage('NetFailed'), [Result]);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  Data := ExpandConstant('{userappdata}\BullBox');
  if DirExists(Data) and not UninstallSilent then
    if MsgBox(FmtMessage(CustomMessage('RemoveData'), [Data]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(Data, True, True, True);
end;
