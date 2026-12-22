; Tobira installer. Built by scripts/build-installer.ps1, which supplies the defines checked below.
;
; Tobira is installed per user as a normal program: no administrator rights and a single entry in
; Settings > Apps, whose uninstaller asks whether to delete the data.

#ifndef AppVersion
  #error Run scripts/build-installer.ps1: it supplies AppVersion, PublishDir, IconFile and OutputDir.
#endif

#define AppName "Tobira"
; Must match the id the app sets for itself in App.xaml.cs.
#define UserModelId "kurojs.Tobira"
#define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\{B2F6C1D8-4E7A-4B35-9A21-6D0E5C8F1A47}_is1"

[Setup]
AppId={{B2F6C1D8-4E7A-4B35-9A21-6D0E5C8F1A47}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=kurojs
AppPublisherURL=https://github.com/kurojs/Tobira
AppSupportURL=https://github.com/kurojs/Tobira/issues
AppUpdatesURL=https://github.com/kurojs/Tobira/releases
VersionInfoVersion={#AppVersion}.0
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
WizardStyle=modern
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\app\Tobira.exe
UninstallDisplayName={#AppName}
OutputDir={#OutputDir}
OutputBaseFilename=Tobira-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
; An update replaces files of a running app, so it is closed first.
CloseApplications=yes
RestartApplications=no
LanguageDetectionMethod=uilanguage
ShowLanguageDialog=no
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[CustomMessages]
english.LaunchTobira=Open Tobira
english.DeleteDataPrompt=Also delete your Tobira data?%n%nThis removes your library, subscriptions, listening history, settings, dictionaries and the episodes downloaded to the default folder.%n%nChoose No to keep them: Tobira picks them up again if you reinstall it.
english.ErrDowngrade=A newer version of Tobira is already installed. Uninstall it first if you really want an older one.
spanish.LaunchTobira=Abrir Tobira
spanish.DeleteDataPrompt=¿Eliminar también tus datos de Tobira?%n%nSe borrarán tu biblioteca, suscripciones, historial de escucha, ajustes, diccionarios y los episodios descargados en la carpeta predeterminada.%n%nElige No para conservarlos: Tobira los recupera si lo vuelves a instalar.
spanish.ErrDowngrade=Ya hay una versión más reciente de Tobira instalada. Desinstálala primero si de verdad quieres una anterior.
japanese.LaunchTobira=Tobira を起動する
japanese.DeleteDataPrompt=Tobira のデータも削除しますか？%n%nライブラリ、登録した番組、再生履歴、設定、辞書、既定のフォルダーにダウンロードしたエピソードが削除されます。%n%n「いいえ」を選ぶとデータは残り、Tobira を再インストールしたときにそのまま使えます。
japanese.ErrDowngrade=より新しいバージョンの Tobira が既にインストールされています。古いバージョンに戻す場合は、先にアンインストールしてください。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Files that a newer version no longer ships must not stay behind.
Type: filesandordirs; Name: "{app}\app"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}\app"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\app\Tobira.exe"; AppUserModelID: "{#UserModelId}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\app\Tobira.exe"; AppUserModelID: "{#UserModelId}"; Tasks: desktopicon

[Run]
Filename: "{app}\app\Tobira.exe"; Description: "{cm:LaunchTobira}"; Flags: nowait postinstall skipifsilent
; An update started from inside the app runs silently, so the app is reopened without asking.
Filename: "{app}\app\Tobira.exe"; Flags: nowait; Check: WizardSilent

[Code]
var
  DeleteData: Boolean;

procedure RunPowerShell(Command: String);
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -Command "' + Command + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function InitializeSetup(): Boolean;
var
  Installed: String;
  Existing, Incoming: Int64;
begin
  Result := True;
  if RegQueryStringValue(HKCU, '{#UninstallKey}', 'DisplayVersion', Installed) and
     StrToVersion(Installed, Existing) and StrToVersion('{#AppVersion}', Incoming) and
     (ComparePackedVersion(Existing, Incoming) > 0) then
  begin
    SuppressibleMsgBox(CustomMessage('ErrDowngrade'), mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

{ Asked before anything is removed. A silent uninstall keeps the data unless /DELETEDATA=yes is passed. }
function InitializeUninstall(): Boolean;
begin
  Result := True;
  DeleteData := CompareText(ExpandConstant('{param:DELETEDATA|no}'), 'yes') = 0;
  if not UninstallSilent then
    DeleteData := MsgBox(CustomMessage('DeleteDataPrompt'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { A running app, maybe hidden in the tray, would keep its files locked. }
    Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM Tobira.exe /T /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(1500);
  end;
  if (CurUninstallStep = usPostUninstall) and DeleteData then
  begin
    DelTree(ExpandConstant('{localappdata}\Tobira'), True, True, True);
    { The API keys are in Windows Credential Manager, outside the data folder. }
    RunPowerShell('$null = [Windows.Security.Credentials.PasswordVault,Windows.Security.Credentials,ContentType=WindowsRuntime]; ' +
      '$v = New-Object Windows.Security.Credentials.PasswordVault; ' +
      'foreach ($s in ''gemini'', ''groq'', ''deepl'') { try { $v.Remove($v.Retrieve(''Tobira.Transcription'', $s)) } catch { } }');
  end;
end;
