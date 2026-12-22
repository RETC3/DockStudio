; Installer di DockPassword (Inno Setup 6).
; Di solito si crea con:  scripts\publish-dockpassword.ps1 -Installer
; oppure a mano, dopo la pubblicazione x64 e ARM64:  ISCC.exe /DAppVersion=0.1.0 installer\DockPassword.iss
;
; Installazione per l'utente corrente (non chiede i permessi di amministratore):
; %LOCALAPPDATA%\Programs\DockPassword, collegamento nel menu Start, disinstallazione da "App installate".
; Contiene l'exe per x64 e quello per ARM64: si installa quello adatto al computer.
; L'archivio delle password sta in %APPDATA%\DockPassword e la disinstallazione NON lo tocca.

#ifndef AppVersion
  #define AppVersion GetVersionNumbersString(AddBackslash(SourcePath) + "..\dist\dockpassword\win-x64\DockPassword.exe")
#endif
#define AppExe "DockPassword.exe"
#define AppMutexName "DockPassword.Running"
#define PrivacyKey "Software\DockPassword\Privacy"

[Setup]
AppId={{7A6D1C52-90EF-4B3B-8C1E-2F4B7D0A9E63}
AppName=DockPassword
AppVersion={#AppVersion}
AppVerName=DockPassword {#AppVersion}
AppPublisher=DockStudio
AppPublisherURL=https://getdockstudio.it/dockpassword/
AppSupportURL=https://getdockstudio.it/dockpassword/
AppUpdatesURL=https://getdockstudio.it/dockpassword/
VersionInfoVersion={#AppVersion}
VersionInfoCompany=DockStudio
VersionInfoDescription=Installer di DockPassword
DefaultDirName={autopf}\DockPassword
DefaultGroupName=DockPassword
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SourceDir=..
OutputDir=dist
OutputBaseFilename=DockPassword-Setup-{#AppVersion}
SetupIconFile=src\DockPassword\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName=DockPassword
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
; se DockPassword è aperto durante un'installazione manuale, l'installer propone di chiuderlo
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
italian.Startup=Avvia DockPassword con Windows, così la mascotte è sempre sul desktop
english.Startup=Start DockPassword with Windows, so the mascot is always on the desktop
; pagina "Aiutaci a migliorare": stesso testo della finestra dell'app (src/DockStudio.Core/Lang)
italian.PrivacyTitle=Aiutaci a migliorare DockPassword
english.PrivacyTitle=Help us improve DockPassword
italian.PrivacySubtitle=Scegli tu cosa condividere. Puoi cambiare idea in qualsiasi momento dal menu Altro di DockPassword.
english.PrivacySubtitle=You choose what to share. You can change your mind at any time from the More menu in DockPassword.
italian.PrivacyIntro=Puoi scegliere di inviarci alcune informazioni anonime. Servono solo a capire quante persone usano l'app, quanto la usano e quali errori correggere: non a seguire quello che fai.%n%nLe tue password e quello che fai in DockPassword restano sul tuo computer e non vengono mai inviati. Il sito conta i download in forma anonima, senza indirizzo IP.
english.PrivacyIntro=You can choose to send us some anonymous information. It is only used to understand how many people use the app, how much they use it and which bugs to fix: never to follow what you do.%n%nYour passwords and what you do in DockPassword stay on your computer and are never sent. The website counts downloads anonymously, without IP addresses.
italian.PrivacyUsage=Statistiche d'uso anonime: un codice casuale, la versione dell'app e il tempo di utilizzo
english.PrivacyUsage=Anonymous usage statistics: a random code, the app version and the time of use
italian.PrivacyErrors=Segnalazioni degli errori: cosa si è rotto e in quale versione, senza nomi di file né dati personali
english.PrivacyErrors=Error reports: what broke and in which version, with no file names or personal data
italian.StillRunning=DockPassword è ancora aperto.%n%nChiudilo (tasto destro sulla mascotte › Esci) e riprova.
english.StillRunning=DockPassword is still open.%n%nClose it (right-click the mascot › Quit) and try again.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "{cm:Startup}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
; Exe nativo per il processore del computer: ARM64 sui PC con Snapdragon, x64 altrimenti.
Source: "dist\dockpassword\win-x64\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion; Check: not IsArm64
Source: "dist\dockpassword\win-arm64\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion; Check: IsArm64

[Icons]
Name: "{autoprograms}\DockPassword"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\DockPassword"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Mascotte sul desktop all'accesso a Windows: la stessa voce che l'app accende e spegne dal suo menu.
; Negli aggiornamenti senza domande non si tocca: vale quello che l'utente ha scelto nell'app.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DockPassword"; ValueData: """{app}\{#AppExe}"""; Tasks: startup; Check: AskedOrNew

[Run]
; installazione normale: casella "Avvia DockPassword" nell'ultima pagina
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,DockPassword}"; Flags: nowait postinstall skipifsilent
; aggiornamento dall'app (installazione silenziosa): riapre DockPassword alla fine
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: IsUpdate

[Code]
var
  PrivacyPage: TInputOptionWizardPage;
  WasInstalled: Boolean;

function IsUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

// Vero se le domande sono state fatte (installazione normale) o se è la prima installazione.
function AskedOrNew(): Boolean;
begin
  Result := not WizardSilent() or not WasInstalled;
end;

// DockPassword resta aperto con la sola mascotte: gli si chiede di uscire e si aspetta (al massimo 15 s).
// Prima di chiudersi salva quello che si sta scrivendo.
procedure AskAppToExit();
var
  i, Code: Integer;
begin
  if not CheckForMutexes('{#AppMutexName}') or not FileExists(ExpandConstant('{app}\{#AppExe}')) then Exit;
  Exec(ExpandConstant('{app}\{#AppExe}'), '--exit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  i := 0;
  while CheckForMutexes('{#AppMutexName}') and (i < 60) do
  begin
    Sleep(250);
    i := i + 1;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  WasInstalled := FileExists(ExpandConstant('{app}\{#AppExe}'));
  AskAppToExit();
  if CheckForMutexes('{#AppMutexName}') then Result := CustomMessage('StillRunning');
end;

function InitializeSetup(): Boolean;
var
  i: Integer;
begin
  // L'aggiornamento dall'app avvia l'installer e poi chiude DockPassword:
  // si aspetta (al massimo 15 s) che l'app sia uscita prima di copiare i file.
  if IsUpdate() then
  begin
    i := 0;
    while CheckForMutexes('{#AppMutexName}') and (i < 60) do
    begin
      Sleep(250);
      i := i + 1;
    end;
  end;
  Result := True;
end;

// Pagina "Aiutaci a migliorare": due caselle vuote, dopo la scelta delle attività aggiuntive.
// La scelta va nel registro (HKCU\Software\DockPassword\Privacy) e l'app la legge al primo avvio
// (DockStudio.Core.Windows.InstallerPrivacyChoice). Negli aggiornamenti e nelle installazioni silenziose
// la pagina non c'è: se serve, chiede l'app.
procedure InitializeWizard();
begin
  PrivacyPage := CreateInputOptionPage(wpSelectTasks, CustomMessage('PrivacyTitle'), CustomMessage('PrivacySubtitle'),
    CustomMessage('PrivacyIntro'), False, False);
  PrivacyPage.Add(CustomMessage('PrivacyUsage'));
  PrivacyPage.Add(CustomMessage('PrivacyErrors'));
  PrivacyPage.Values[0] := False;
  PrivacyPage.Values[1] := False;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PrivacyPage <> nil) and (PageID = PrivacyPage.ID) and IsUpdate();
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not IsUpdate() and not WizardSilent() then
  begin
    RegWriteDWordValue(HKEY_CURRENT_USER, '{#PrivacyKey}', 'UsageStats', Ord(PrivacyPage.Values[0]));
    RegWriteDWordValue(HKEY_CURRENT_USER, '{#PrivacyKey}', 'ErrorReports', Ord(PrivacyPage.Values[1]));
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  AskAppToExit();
  if UninstallSilent() then
  begin
    // senza finestre non si può chiedere altro: se è ancora aperto si rinuncia
    Result := not CheckForMutexes('{#AppMutexName}');
    Exit;
  end;
  while CheckForMutexes('{#AppMutexName}') do
  begin
    if MsgBox(CustomMessage('StillRunning'), mbError, MB_RETRYCANCEL) = IDCANCEL then
    begin
      Result := False;
      Exit;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // Una scelta dell'installer mai letta dall'app non deve restare nel registro.
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DockPassword');
    RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, '{#PrivacyKey}');
    RegDeleteKeyIfEmpty(HKEY_CURRENT_USER, 'Software\DockPassword');
  end;
end;
