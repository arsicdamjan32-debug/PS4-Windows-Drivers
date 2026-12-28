; Build through setup/build.py. Only files from the verified manifest are included.
#define Product "Liverpool Graphics"
#define PanelVersion "0.9.3"
#define Repo "https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers"
#ifdef Smoke
  #define Location "{src}\PrivateInstall"
  #define Desktop "{app}\Links\Desktop"
  #define StartMenu "{app}\Links\Start"
  #define Startup "{app}\Links\Startup"
#else
  #define Location "{autopf}\Liverpool Graphics"
  #define Desktop "{commondesktop}"
  #define StartMenu "{commonprograms}\Liverpool Graphics"
  #define Startup "{commonstartup}"
#endif

[Setup]
#ifdef Smoke
AppId=Liverpool.Graphics.PrivateTest
PrivilegesRequired=lowest
CreateUninstallRegKey=no
#else
AppId=Liverpool.Graphics.PS4
PrivilegesRequired=admin
#endif
AppName={#Product}
AppVersion={#PanelVersion}
AppPublisher=Liverpool community project
AppPublisherURL={#Repo}
AppSupportURL={#Repo}/issues
AppUpdatesURL={#Repo}/releases
VersionInfoVersion={#PanelVersion}.0
VersionInfoDescription=Liverpool Graphics Setup
SetupArchitecture=x64
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
DefaultDirName={#Location}
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
; Show the console check and shortcuts together on the only options page.
DisableWelcomePage=yes
DisableReadyPage=yes
UsePreviousTasks=yes
UninstallDisplayIcon={app}\Panel\Liverpool.exe
UninstallDisplayName=Liverpool Graphics
AppMutex=Local\Liverpool.Graphics.Panel
SetupMutex=Global\Liverpool.Graphics.Installer
CloseApplications=no
RestartApplications=no
AllowCancelDuringInstall=yes
WizardStyle=modern dark windows11 includetitlebar
WizardBackColor=#141418
WizardSizePercent=114
SetupIconFile={#Work}\app.ico
WizardImageFile={#Work}\hero.png
WizardSmallImageFile={#Work}\small.png
Compression=lzma2/normal
SolidCompression=yes
OutputBaseFilename=Liverpool-Setup-v{#PanelVersion}-x64

[LangOptions]
DialogFontName=Segoe UI
DialogFontSize=10
WelcomeFontName=Segoe UI
WelcomeFontSize=18

[Messages]
WizardSelectTasks=Liverpool Graphics {#PanelVersion}
SelectTasksDesc=Windows x64
SelectTasksLabel2=Setup keeps your game profiles and active driver.
FinishedHeadingLabel=Liverpool Graphics is ready
FinishedLabel=Open Liverpool from Start or your desktop. Click the tray icon once to bring the panel back.
SetupAppRunningError=Close %1 before continuing.%n%nRight-click the Liverpool tray icon and choose Exit, or press Alt+F4 in the panel. Close Compact if it is running. Then click OK.
UninstallAppRunningError=Close %1 before removing it.%n%nRight-click the Liverpool tray icon and choose Exit, or press Alt+F4 in the panel. Then click OK.
ConfirmUninstall=Remove %1 and its shortcuts?%n%nWindows drivers, local test certificates and game profiles stay in place. See INSTALL.md before removing an active display driver.

[Tasks]
Name: "desktop"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts for all users"
Name: "tray"; Description: "Start in the system &tray at sign-in"; GroupDescription: "Shortcuts for all users"; Flags: unchecked; Check: FullPanel

[Files]
#include Work + "\files.iss"

[InstallDelete]
; Only clear previously managed links. No wildcard cleanup of user directories.
Type: files; Name: "{#Desktop}\Liverpool Graphics.lnk"; Tasks: not desktop; Check: Repairing
Type: files; Name: "{#Startup}\Liverpool Graphics.lnk"; Check: RemoveStartup
Type: files; Name: "{#StartMenu}\GPU setup.lnk"; Check: RemoveSetupLink
Type: files; Name: "{#StartMenu}\Liverpool Compact.lnk"; Check: RemoveSetupLink

[Icons]
Name: "{#StartMenu}\Liverpool Graphics"; Filename: "{app}\Panel\{code:PanelFile}"; WorkingDir: "{app}\Panel"; IconFilename: "{app}\Panel\Liverpool.exe"
Name: "{#Desktop}\Liverpool Graphics"; Filename: "{app}\Panel\{code:PanelFile}"; WorkingDir: "{app}\Panel"; IconFilename: "{app}\Panel\Liverpool.exe"; Tasks: desktop
Name: "{#StartMenu}\GPU setup"; Filename: "{app}\Panel\Liverpool.exe"; Parameters: "--setup"; WorkingDir: "{app}\Panel"; Check: FullPanel
Name: "{#StartMenu}\Liverpool Compact"; Filename: "{app}\Panel\Compact.exe"; WorkingDir: "{app}\Panel"; IconFilename: "{app}\Panel\Liverpool.exe"; Check: FullPanel
Name: "{#Startup}\Liverpool Graphics"; Filename: "{app}\Panel\Liverpool.exe"; Parameters: "--tray"; WorkingDir: "{app}\Panel"; Tasks: tray; Check: FullPanel

[Run]
Filename: "{app}\Panel\Liverpool.exe"; Parameters: "--setup"; WorkingDir: "{app}\Panel"; Description: "Open GPU setup to check this PS4"; Flags: postinstall runasoriginaluser nowait skipifsilent; Check: ConsoleDetected
Filename: "{app}\Panel\Liverpool.exe"; WorkingDir: "{app}\Panel"; Description: "Launch Liverpool Graphics"; Flags: postinstall runasoriginaluser nowait skipifsilent; Check: PanelOnly
Filename: "{app}\Panel\Compact.exe"; WorkingDir: "{app}\Panel"; Description: "Launch Liverpool Compact"; Flags: postinstall runasoriginaluser nowait skipifsilent; Check: CompactOnly

[Code]
var
  Compact, Console, Repair, Incomplete: Boolean;
  VerifiedFiles: Integer;
  Summary, Action: String;

function FullPanel: Boolean;
begin Result := not Compact; end;
function PanelOnly: Boolean;
begin Result := (not Incomplete) and (not Compact) and (not Console); end;
function CompactOnly: Boolean;
begin Result := (not Incomplete) and Compact; end;
function ConsoleDetected: Boolean;
begin Result := (not Incomplete) and Console and (not Compact); end;
function Repairing: Boolean;
begin Result := Repair; end;
function RemoveStartup: Boolean;
begin Result := Repair and (Compact or (not WizardIsTaskSelected('tray'))); end;
function RemoveSetupLink: Boolean;
begin Result := Repair and Compact; end;
function PanelFile(Param: String): String;
begin
  if Compact then Result := 'Compact.exe' else Result := 'Liverpool.exe';
end;

procedure VerifyInstalled(Expected: String);
var
  Path: String;
begin
  Path := ExpandConstant(CurrentFileName);
#ifdef Smoke
  if (ExpandConstant('{param:TestMismatch|0}') = '1') and (ExtractFileName(Path) = 'INSTALL.md') then Expected := '';
#endif
  try
    if CompareText(GetSHA256OfFile(Path), Expected) = 0 then
      VerifiedFiles := VerifiedFiles + 1
    else Log('Verification failed for ' + Path);
  except
    Log('Verification error for ' + Path + ' - ' + GetExceptionMessage);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  Log('Liverpool verified files ' + IntToStr(VerifiedFiles) + ' of {#FileCount}');
  Incomplete := VerifiedFiles <> {#FileCount};
  if Incomplete then begin
    WizardForm.FinishedHeadingLabel.Caption := 'Repair required';
    WizardForm.FinishedLabel.Caption := 'Setup could not verify every file. Download a fresh installer and run it again before using Liverpool.';
    SuppressibleMsgBox(WizardForm.FinishedLabel.Caption, mbError, MB_OK, IDOK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if Incomplete then Result := 12 else Result := 0;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CompareText(WizardDirValue, ExpandConstant('{#Location}')) <> 0 then
    Result := 'Install to the default Liverpool Graphics directory.';
end;

function Detect: Integer;
var
  Code: Integer;
  Release: Cardinal;
begin
  Result := 103;
#ifdef Smoke
  if ExpandConstant('{param:TestCompact|0}') = '1' then Exit;
  if ExpandConstant('{param:TestPro|0}') = '1' then begin Result := 79924; Exit; end;
  if ExpandConstant('{param:TestSlim|0}') = '1' then begin Result := 19923; Exit; end;
  if ExpandConstant('{param:TestOffline|0}') = '1' then begin Result := 100; Exit; end;
#endif
  if not RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full',
                            'Release', Release) or (Release < 528040) then Exit;
  if not FileExists(ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\clr.dll')) then Exit;
  ExtractTemporaryFile('Liverpool.exe');
  ExtractTemporaryFile('LiverpoolGpu.dll');
  if Exec(ExpandConstant('{tmp}\Liverpool.exe'), '--setup-detect', ExpandConstant('{tmp}'),
          SW_HIDE, ewWaitUntilTerminated, Code) then Result := Code;
end;

procedure InitializeWizard;
var
  Code, Id, Flags: Integer;
  Model, Status, Advice, Previous: String;
begin
  Repair := FileExists(ExpandConstant('{#Location}\unins000.dat'));
  Code := Detect;
  Log('Liverpool detection code ' + IntToStr(Code));
  Id := Code mod 10000;
  Flags := Code div 10000;
  Model := '';
  case Id of
    9920, 9922: Model := 'PS4 Fat';
    9923: Model := 'PS4 Slim';
    9924: Model := 'PS4 Pro';
  end;
  Console := (Model <> '') and (Code > 0) and (Flags <= 7);
  Compact := (not Console) and (Code <> 100) and (Code <> 101) and (Code <> 102);
  Action := 'Install';
  if Repair then begin
    Action := 'Repair';
    if GetVersionNumbersString(ExpandConstant('{#Location}\Panel\Liverpool.exe'), Previous) then begin
#ifdef Smoke
      if ExpandConstant('{param:TestUpgrade|0}') = '1' then Previous := '0.9.2.0';
#endif
      if Previous <> '{#PanelVersion}.0' then Action := 'Update';
    end;
  end;
  if Compact then begin
    Summary := 'Compact mode   /   Full panel unavailable';
    Advice := 'Shortcuts will open the limited launcher. Restore .NET Framework 4.8 and Windows graphics components, then rerun Setup for driver controls.';
    WizardForm.FinishedHeadingLabel.Caption := 'Liverpool Compact is ready';
    WizardForm.FinishedLabel.Caption := Advice;
  end else if Console then begin
    Summary := Model + '   /   1002:' + IntToStr(Id);
    Status := '';
    if (Flags and 1) = 0 then Status := Status + ', 42EDK II';
    if (Flags and 4) = 0 then Status := Status + ', PS4F firmware';
    if (Flags and 2) = 0 then Status := Status + ', Test Mode';
    if not FileExists(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe')) then
      Status := Status + ', Windows PowerShell';
    if Status = '' then
      Advice := 'Use GPU setup after installation to check your driver. Changing it requires separate approval.'
    else begin
      Delete(Status, 1, 2);
      Advice := 'Before changing drivers, check ' + Status + '. You can still open the panel and save a report.';
    end;
    WizardForm.FinishedLabel.Caption := Advice + #13#10#13#10 +
      'Driver changes can interrupt HDMI. Keep a recovery USB ready.';
  end else begin
    case Code of
      100: Summary := 'Panel only   /   No PS4 GPU detected';
      101: Summary := 'Panel only   /   Conflicting display IDs';
      else Summary := 'Panel only   /   Device check unavailable';
    end;
    Advice := 'The dashboard and launcher are available. Driver setup requires one supported PS4 display adapter running under 42EDK II.';
    WizardForm.FinishedLabel.Caption := Advice;
  end;
  Log('Liverpool wizard ' + Action + ' / ' + Summary + ' / ' + Advice);
  WizardForm.SelectTasksLabel.Caption := 'Setup copies the app and driver files. Your active driver, game profiles and boot settings stay in place.' + #13#10#13#10 + Advice;
  WizardForm.IncTopDecHeight(WizardForm.TasksList, WizardForm.AdjustLabelHeight(WizardForm.SelectTasksLabel));
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then begin
    WizardForm.PageNameLabel.Caption := Action + ' {#Product} {#PanelVersion}';
    WizardForm.PageDescriptionLabel.Caption := Summary;
    WizardForm.NextButton.Caption := '&' + Action;
  end;
end;
