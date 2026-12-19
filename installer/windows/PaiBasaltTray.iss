; Pai Basalt Tray — Windows installer (Inno Setup 6+)
; Build:  iscc installer\windows\PaiBasaltTray.iss   (after publishing dist\win-x64\PaiBasaltTray.exe)

#define MyAppName "Pai Basalt Tray"
#define MyAppVersion "1.0.3"
#define MyAppPublisher "Pai"
#define MyAppExeName "PaiBasaltTray.exe"
#define RootDir "..\.."

[Setup]
AppId={{7C1B6E4A-5D2F-4E8B-9A61-3F0C2D8B7E51}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppComments=Tray controller for the Basalt-RTX40 LLM server
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#RootDir}\dist\installer
OutputBaseFilename=PaiBasaltTray-Setup-{#MyAppVersion}
SetupIconFile={#RootDir}\src\PaiBasaltTray\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ShowLanguageDialog=auto
CloseApplications=yes
VersionInfoVersion={#MyAppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
english.AutoStartTask=Start Pai Basalt Tray when Windows starts
russian.AutoStartTask=Запускать Pai Basalt Tray при входе в Windows
spanish.AutoStartTask=Iniciar Pai Basalt Tray al iniciar Windows
french.AutoStartTask=Démarrer Pai Basalt Tray au démarrage de Windows
italian.AutoStartTask=Avvia Pai Basalt Tray all'avvio di Windows
korean.AutoStartTask=Windows가 시작될 때 Pai Basalt Tray 실행
turkish.AutoStartTask=Windows başladığında Pai Basalt Tray'i başlat
arabic.AutoStartTask=تشغيل Pai Basalt Tray عند بدء تشغيل Windows

english.DesktopIconTask=Create a desktop shortcut
russian.DesktopIconTask=Создать ярлык на рабочем столе
spanish.DesktopIconTask=Crear un acceso directo en el escritorio
french.DesktopIconTask=Créer un raccourci sur le Bureau
italian.DesktopIconTask=Crea un collegamento sul desktop
korean.DesktopIconTask=바탕 화면 바로 가기 만들기
turkish.DesktopIconTask=Masaüstü kısayolu oluştur
arabic.DesktopIconTask=إنشاء اختصار على سطح المكتب

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#RootDir}\dist\win-x64\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RootDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RootDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// При первой установке создаём settings.json с выбранным в установщике языком
// и выбранным автозапуском; сам мастер первого запуска предложит скачать Basalt,
// проверит Python/FFmpeg и создаст API-ключ.
function JsonBool(B: Boolean): String;
begin
  if B then Result := 'true' else Result := 'false';
end;

procedure WriteInitialSettings();
var
  SettingsDir, SettingsFile, LangCode, Json: String;
  AutoStart: Boolean;
begin
  SettingsDir := ExpandConstant('{userappdata}\PaiBasaltTray');
  SettingsFile := SettingsDir + '\settings.json';
  if FileExists(SettingsFile) then Exit;
  case ActiveLanguage of
    'russian': LangCode := 'ru';
    'spanish': LangCode := 'es';
    'french': LangCode := 'fr';
    'italian': LangCode := 'it';
    'korean': LangCode := 'ko';
    'turkish': LangCode := 'tr';
    'arabic': LangCode := 'ar';
  else
    LangCode := 'en';
  end;
  AutoStart := WizardIsTaskSelected('autostart');
  ForceDirectories(SettingsDir);
  Json := '{' + #13#10 +
    '  "Language": "' + LangCode + '",' + #13#10 +
    '  "AutoStartWithWindows": ' + JsonBool(AutoStart) + ',' + #13#10 +
    '  "FirstRunDone": false' + #13#10 +
    '}' + #13#10;
  SaveStringToFile(SettingsFile, Json, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    WriteInitialSettings();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  SettingsFile: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'PaiBasaltTray');
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    SettingsFile := ExpandConstant('{userappdata}\PaiBasaltTray\settings.json');
    // настройки не удаляем: там могут быть пути к серверу и моделям
  end;
end;
