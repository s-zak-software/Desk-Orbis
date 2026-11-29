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
VersionInfoVersion={#AppVersion}

; ユーザーごとのインストール（管理者権限不要）。{autopf} は %LOCALAPPDATA%\Programs になる。
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
UsePreviousAppDir=yes

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

SetupIconFile=..\src\DeskOrbis\Assets\DeskOrbis.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
; 言語は Windows の表示言語から自動で選ぶ（選択画面は出さない）
ShowLanguageDialog=auto
Compression=lzma2/ultra64
SolidCompression=yes

OutputDir=..\publish
OutputBaseFilename=Desk-Orbis-{#AppVersion}-setup

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
ja.AutoStart=Windows の起動時に Desk-Orbis を起動する
en.AutoStart=Start Desk-Orbis when Windows starts
ja.DeleteSettings=設定ファイル（登録した項目やカテゴリ）も削除しますか？%n%n「いいえ」を選ぶと設定は残り、再インストール時にそのまま使えます。
en.DeleteSettings=Also delete your settings (registered items and categories)?%n%nChoose "No" to keep them for a future reinstall.

[Tasks]
; 自動起動は初めてのインストールのときだけ選ぶ。上書き更新では表示せず、今の状態（アプリの設定画面で変えたもの）を保つ
Name: "autostart"; Description: "{cm:AutoStart}"; Check: IsFreshInstall
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#AppExePath}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; 自動起動。アプリの設定画面と同じ場所・値名（Services\AutoStart.cs と揃える）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
  ValueData: """{app}\{#AppExe}"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; サイレントでの更新（/SILENT・/VERYSILENT）では、終了させた常駐を自動で起動し直す
Filename: "{app}\{#AppExe}"; Flags: nowait skipifnotsilent

[UninstallDelete]
Type: files; Name: "{app}\README.txt"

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

// 常駐中の Desk-Orbis を終了する（上書き・削除できるように）
procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(300);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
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
    StopRunningApp();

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
