; Installer di DockPost (Inno Setup 6).
; Di solito si crea con:  scripts\publish-dockpost.ps1 -Installer
; oppure a mano, dopo la pubblicazione x64 e ARM64:  ISCC.exe /DAppVersion=0.1.0 installer\DockPost.iss
;
; Installazione per l'utente corrente (non chiede i permessi di amministratore):
; %LOCALAPPDATA%\Programs\DockPost, collegamento nel menu Start, disinstallazione da "App installate".
; Contiene l'exe per x64 e quello per ARM64: si installa quello adatto al computer.
; La posta scaricata e gli account (%APPDATA%\DockPost) e le password (Gestore credenziali) restano anche
; dopo la disinstallazione: reinstallando si ritrova tutto.

#ifndef AppVersion
  #define AppVersion GetVersionNumbersString(AddBackslash(SourcePath) + "..\dist\dockpost\win-x64\DockPost.exe")
#endif
#define AppExe "DockPost.exe"
#define AppMutexName "DockPost.Running"
#define PrivacyKey "Software\DockPost\Privacy"
#define MailtoProgId "DockPost.mailto"

[Setup]
AppId={{EF1EF9A8-B0EC-4492-BB39-2AFCC6EA2E91}
AppName=DockPost
AppVersion={#AppVersion}
AppVerName=DockPost {#AppVersion}
AppPublisher=DockStudio
AppPublisherURL=https://getdockstudio.it/dockpost/
AppSupportURL=https://getdockstudio.it/dockpost/
AppUpdatesURL=https://getdockstudio.it/dockpost/
VersionInfoVersion={#AppVersion}
VersionInfoCompany=DockStudio
VersionInfoDescription=Installer di DockPost
DefaultDirName={autopf}\DockPost
DefaultGroupName=DockPost
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
SourceDir=..
OutputDir=dist
OutputBaseFilename=DockPost-Setup-{#AppVersion}
SetupIconFile=src\DockPost\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName=DockPost
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
; se DockPost è aperto durante un'installazione manuale, l'installer propone di chiuderlo
CloseApplications=yes
RestartApplications=no
; i link mailto: cambiano programma: Esplora file lo deve sapere
ChangesAssociations=yes

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
italian.MailApp=Usa DockPost per i link di posta (mailto:) e mettilo tra i programmi di posta di Windows
english.MailApp=Use DockPost for email links (mailto:) and list it among the Windows mail apps
italian.Startup=Avvia DockPost all'accesso a Windows, nell'area di notifica, per controllare la posta
english.Startup=Start DockPost when signing in to Windows, in the notification area, to check your mail
italian.MailtoName=Link di posta elettronica (mailto)
english.MailtoName=Email link (mailto)
italian.AppDescription=Posta elettronica: tutte le caselle IMAP in un'unica app, con la posta sul tuo computer.
english.AppDescription=Email: all your IMAP mailboxes in one app, with your mail on your computer.
; pagina "Aiutaci a migliorare": stesso testo della finestra dell'app (src/DockStudio.Core/Lang)
italian.PrivacyTitle=Aiutaci a migliorare DockPost
english.PrivacyTitle=Help us improve DockPost
italian.PrivacySubtitle=Scegli tu cosa condividere. Puoi cambiare idea in qualsiasi momento dalla pagina File di DockPost.
english.PrivacySubtitle=You choose what to share. You can change your mind at any time from the DockPost File page.
italian.PrivacyIntro=Puoi scegliere di inviarci alcune informazioni anonime. Servono solo a capire quante persone usano l'app, quanto la usano e quali errori correggere: non a seguire quello che fai.%n%nLa tua posta, i tuoi contatti e le tue password restano sul tuo computer e non vengono mai inviati. Il sito conta i download in forma anonima, senza indirizzo IP.
english.PrivacyIntro=You can choose to send us some anonymous information. It is only used to understand how many people use the app, how much they use it and which bugs to fix: never to follow what you do.%n%nYour mail, your contacts and your passwords stay on your computer and are never sent. The website counts downloads anonymously, without IP addresses.
italian.PrivacyUsage=Statistiche d'uso anonime: un codice casuale, la versione dell'app e il tempo di utilizzo
english.PrivacyUsage=Anonymous usage statistics: a random code, the app version and the time of use
italian.PrivacyErrors=Segnalazioni degli errori: cosa si è rotto e in quale versione, senza indirizzi, messaggi né dati personali
english.PrivacyErrors=Error reports: what broke and in which version, with no addresses, messages or personal data
italian.StillRunning=DockPost è aperto.%n%nChiudilo (anche dall'icona nell'area di notifica: tasto destro › Esci) e riprova.
english.StillRunning=DockPost is open.%n%nClose it (also from the notification area icon: right-click › Exit) and try again.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "mailapp"; Description: "{cm:MailApp}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "startup"; Description: "{cm:Startup}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Exe nativo per il processore del computer: ARM64 sui PC con Snapdragon, x64 altrimenti.
Source: "dist\dockpost\win-x64\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion; Check: not IsArm64
Source: "dist\dockpost\win-arm64\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion; Check: IsArm64

[Icons]
Name: "{autoprograms}\DockPost"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\DockPost"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Link mailto: un ProgID di DockPost e le "Capabilities" con cui compare in Impostazioni › App predefinite › Posta
; elettronica. Non diventa il programma predefinito da solo: lo sceglie l'utente (anche da File › Opzioni).
Root: HKCU; Subkey: "Software\Classes\{#MailtoProgId}"; ValueType: string; ValueName: ""; ValueData: "{cm:MailtoName}"; Flags: uninsdeletekey; Tasks: mailapp
Root: HKCU; Subkey: "Software\Classes\{#MailtoProgId}"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""; Tasks: mailapp
Root: HKCU; Subkey: "Software\Classes\{#MailtoProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"; Tasks: mailapp
Root: HKCU; Subkey: "Software\Classes\{#MailtoProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: mailapp
Root: HKCU; Subkey: "Software\DockPost\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "DockPost"; Flags: uninsdeletekey; Tasks: mailapp
Root: HKCU; Subkey: "Software\DockPost\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:AppDescription}"; Tasks: mailapp
Root: HKCU; Subkey: "Software\DockPost\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\{#AppExe}"",0"; Tasks: mailapp
Root: HKCU; Subkey: "Software\DockPost\Capabilities\URLAssociations"; ValueType: string; ValueName: "mailto"; ValueData: "{#MailtoProgId}"; Tasks: mailapp
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "DockPost"; ValueData: "Software\DockPost\Capabilities"; Flags: uninsdeletevalue; Tasks: mailapp
; Avvio all'accesso: solo l'icona nell'area di notifica, nessuna finestra (si cambia anche da File › Opzioni).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DockPost"; ValueData: """{app}\{#AppExe}"" --tray"; Flags: uninsdeletevalue; Tasks: startup

[Run]
; installazione normale: casella "Avvia DockPost" nell'ultima pagina
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,DockPost}"; Flags: nowait postinstall skipifsilent
; aggiornamento dall'app (installazione silenziosa): riapre DockPost alla fine
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: IsUpdate

[Code]
var
  PrivacyPage: TInputOptionWizardPage;

function IsUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

function InitializeSetup(): Boolean;
var
  i: Integer;
begin
  // L'aggiornamento dall'app avvia l'installer e poi chiude DockPost:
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
// La scelta va nel registro (HKCU\Software\DockPost\Privacy) e l'app la legge al primo avvio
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
var
  i: Integer;
begin
  Result := True;
  if UninstallSilent() then
  begin
    // senza finestre non si può chiedere di chiudere l'app: si aspetta un po' e poi si rinuncia
    i := 0;
    while CheckForMutexes('{#AppMutexName}') and (i < 60) do
    begin
      Sleep(250);
      i := i + 1;
    end;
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
    RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, '{#PrivacyKey}');
    RegDeleteKeyIfEmpty(HKEY_CURRENT_USER, 'Software\DockPost');
  end;
end;
