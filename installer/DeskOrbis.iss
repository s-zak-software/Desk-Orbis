; Desk-Orbis インストーラー（Inno Setup 6）
; ビルドは build\publish.ps1 から行う（publish\standalone\DeskOrbis.exe を同梱する）。
; 手動でビルドする場合は、先に dotnet publish で exe を作ってから
;   ISCC.exe installer\DeskOrbis.iss   または Inno Setup Compiler で開いて Compile
; バージョンは同梱する exe のファイルバージョン（csproj の <Version>）から自動で取得する。
; 必要なら /DAppVersion=x.y.z で上書きできる。

#define AppName "Desk-Orbis"
#define AppExe "DeskOrbis.exe"
#define AppExePath AddBackslash(SourcePath) + "..\publish\standalone\" + AppExe

#if !FileExists(AppExePath)
  #error publish\standalone\DeskOrbis.exe がありません。先に dotnet publish（または build\publish.ps1）でアプリを作成してください。
#endif

#ifndef AppVersion
  #define VerMajor
  #define VerMinor
  #define VerRev
  #define VerBuild
  #expr GetVersionComponents(AppExePath, VerMajor, VerMinor, VerRev, VerBuild)
  #define AppVersion Str(VerMajor) + "." + Str(VerMinor) + "." + Str(VerRev)
#endif

[Setup]
; AppId はインストールの識別子。変更すると別アプリ扱いになるため固定する。
AppId={{A054AA1D-362F-4205-884F-BC321B652861}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=s.zak.software
AppPublisherURL=https://github.com/s-zak-software/Desk-Orbis
AppSupportURL=https://github.com/s-zak-software/Desk-Orbis/issues
AppUpdatesURL=https://github.com/s-zak-software/Desk-Orbis/releases
AppCopyright=Copyright (c) 2026 s.zak.software. All rights reserved.
VersionInfoVersion={#AppVersion}
VersionInfoCopyright=Copyright (c) 2026 s.zak.software. All rights reserved.
; 使用許諾は [Languages] で言語ごとに指定する（日本語は日本語＋英語の LICENSE.txt、ほかは英語の条件）。同意しないとインストールできない

; ユーザーごとのインストール（管理者権限不要）。{autopf} は %LOCALAPPDATA%\Programs になる。
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
UsePreviousAppDir=yes

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; .NET 10 が動く Windows 10 1607（14393）以降
MinVersion=10.0.14393

SetupIconFile=..\src\DeskOrbis\Assets\DeskOrbis.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
; 最初に言語を選ぶ（Windows の表示言語の言語を選んだ状態で出す）。選んだ言語はアプリの初期の言語にもなる（下の Registry の Language）
ShowLanguageDialog=yes
LanguageDetectionMethod=uilanguage
Compression=lzma2/ultra64
SolidCompression=yes

OutputDir=..\publish
OutputBaseFilename=Desk-Orbis-{#AppVersion}-setup

[Languages]
; Name はアプリの言語のコード（Localization\L.cs の L.All。ハイフン・大文字小文字は区別しない）と対応させる
; 先頭の言語は、Windows の表示言語が一覧に無いときの既定になるので英語にする
Name: "en"; MessagesFile: "compiler:Default.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"; LicenseFile: "..\LICENSE.txt"
Name: "zhhans"; MessagesFile: "Languages\ChineseSimplified.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "zhhant"; MessagesFile: "Languages\ChineseTraditional.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"; LicenseFile: "..\build\LICENSE.en.txt"
Name: "vi"; MessagesFile: "Languages\Vietnamese.isl"; LicenseFile: "..\build\LICENSE.en.txt"

[CustomMessages]
ja.AutoStart=Windows の起動時に Desk-Orbis を起動する
en.AutoStart=Start Desk-Orbis when Windows starts
zhhans.AutoStart=Windows 启动时启动 Desk-Orbis
zhhant.AutoStart=Windows 啟動時啟動 Desk-Orbis
ko.AutoStart=Windows 시작 시 Desk-Orbis 실행
de.AutoStart=Desk-Orbis beim Start von Windows starten
fr.AutoStart=Lancer Desk-Orbis au démarrage de Windows
es.AutoStart=Iniciar Desk-Orbis al iniciar Windows
ptbr.AutoStart=Iniciar o Desk-Orbis ao iniciar o Windows
vi.AutoStart=Khởi chạy Desk-Orbis khi Windows khởi động
ja.DeleteSettings=設定ファイル（登録した項目やカテゴリ）も削除しますか？%n%n「いいえ」を選ぶと設定は残り、再インストール時にそのまま使えます。
en.DeleteSettings=Also delete your settings (registered items and categories)?%n%nChoose "No" to keep them for a future reinstall.
zhhans.DeleteSettings=是否同时删除设置（已注册的项目和类别）？%n%n选择“否”将保留设置，重新安装后可继续使用。
zhhant.DeleteSettings=是否同時刪除設定（已登錄的項目和類別）？%n%n選擇「否」將保留設定，重新安裝後可繼續使用。
ko.DeleteSettings=설정(등록한 항목과 범주)도 삭제하시겠습니까?%n%n"아니요"를 선택하면 설정이 남아 다시 설치할 때 그대로 사용할 수 있습니다.
de.DeleteSettings=Auch die Einstellungen (registrierte Elemente und Kategorien) löschen?%n%nWählen Sie „Nein“, um sie für eine spätere Neuinstallation zu behalten.
fr.DeleteSettings=Supprimer également vos paramètres (éléments et catégories enregistrés) ?%n%nChoisissez « Non » pour les conserver en vue d'une réinstallation.
es.DeleteSettings=¿Eliminar también la configuración (elementos y categorías registrados)?%n%nElija "No" para conservarla para una futura reinstalación.
ptbr.DeleteSettings=Excluir também as configurações (itens e categorias registrados)?%n%nEscolha "Não" para mantê-las para uma futura reinstalação.
vi.DeleteSettings=Xóa cả cài đặt (các mục và danh mục đã đăng ký)?%n%nChọn "Không" để giữ lại cho lần cài đặt sau.

[Tasks]
; 自動起動は初めてのインストールのときだけ選ぶ。上書き更新では表示せず、今の状態（アプリの設定画面で変えたもの）を保つ
Name: "autostart"; Description: "{cm:AutoStart}"; Check: IsFreshInstall
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AppExePath}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme; Languages: ja
Source: "..\build\README.en.txt"; DestDir: "{app}"; DestName: "README.txt"; Flags: ignoreversion isreadme; Languages: en zhhans zhhant ko de fr es ptbr vi
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; インストールで選んだ言語。アプリの言語が「自動」のときに使う（Localization\L.cs）
Root: HKCU; Subkey: "Software\Desk-Orbis"; ValueType: string; ValueName: "Language"; ValueData: "{language}"; Flags: uninsdeletekey
; 自動起動。アプリの設定画面と同じ場所・値名（Services\AutoStart.cs と揃える）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
  ValueData: """{app}\{#AppExe}"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; サイレントでの更新（/SILENT・/VERYSILENT）では、終了させた常駐を自動で起動し直す
; 管理者として実行したインストーラーからでも、アプリは普段の権限で起動する（管理者で動くとエクスプローラーからのドロップを受け取れないため）
Filename: "{app}\{#AppExe}"; Flags: nowait skipifnotsilent runasoriginaluser

[UninstallDelete]
Type: files; Name: "{app}\README.txt"
Type: files; Name: "{app}\LICENSE.txt"
Type: files; Name: "{app}\THIRD-PARTY-NOTICES.txt"

[Code]
var
  FreshInstall: Boolean;

// 既にインストールされているか（上書き更新か）。インストール前に調べておく
function InitializeSetup(): Boolean;
begin
  FreshInstall := not RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A054AA1D-362F-4205-884F-BC321B652861}_is1');
  Result := True;
end;

function IsFreshInstall(): Boolean;
begin
  Result := FreshInstall;
end;

function OpenEvent(DesiredAccess: Cardinal; InheritHandle: Integer; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Handle: THandle): Integer;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Integer;
  external 'CloseHandle@kernel32.dll stdcall';

// 常駐中の Desk-Orbis を終了する（上書き・削除できるように）。
// まずアプリに終了を頼み（通知領域のアイコンを片付け、設定画面の未保存の変更を確認させる）、終わらなければ強制終了する
procedure StopRunningApp(Silent: Boolean);
var
  ResultCode, Waited, Limit: Integer;
  ExitEvent: THandle;
begin
  ExitEvent := OpenEvent($0002 { EVENT_MODIFY_STATE }, 0, 'Local\DeskOrbis.Exit');
  if ExitEvent <> 0 then
  begin
    SetEvent(ExitEvent);
    CloseHandle(ExitEvent);
    // 対話式なら、未保存の確認に答える時間を取る
    if Silent then Limit := 5000 else Limit := 60000;
    Waited := 0;
    while CheckForMutexes('Local\DeskOrbis.SingleInstance') and (Waited < Limit) do
    begin
      Sleep(200);
      Waited := Waited + 200;
    end;
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp(WizardSilent());
  Result := '';
end;

// 初めてのインストールで自動起動を選ばなかった場合は、残っていた登録（以前のアンインストール漏れなど）を消す
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and FreshInstall then
  begin
    if WizardIsTaskSelected('autostart') then
      // 以前のインストールでタスクマネージャーから無効にした記録が残っていると起動しないため消す
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', '{#AppName}')
    else
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // 確認で「はい」を選んだ後（ファイルを消す直前）に終了させる
  if CurUninstallStep = usUninstall then
    StopRunningApp(UninstallSilent());

  if CurUninstallStep = usPostUninstall then
  begin
    // アプリが登録した自動起動と、タスクマネージャーでの有効/無効の記録も消す
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', '{#AppName}');

    if not UninstallSilent() then
      if MsgBox(CustomMessage('DeleteSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(ExpandConstant('{userappdata}\{#AppName}'), True, True, True);
  end;
end;
