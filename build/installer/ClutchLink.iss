; ClutchLink 설치 프로그램 (M13 설계 B). build/build.ps1이 게이트 빌드 exe와 같은 바이트를 입력으로 컴파일한다.
; 직접 컴파일하지 않는다: 입력 폴더(Stage)·출력 폴더(OutDir)·버전(AppVersion)을 /D로 받는다.
;   Stage: ClutchLink.exe, LICENSE.txt, TERMS.txt, THIRD-PARTY-NOTICES.txt, 읽어보기.txt, 도움말.html, setup-terms.txt(마법사 표시용 BOM 사본)
; 형태: 사용자별 설치(관리자 권한 없음), Windows 11 22621 이상 x64, 한국어 마법사, 사용 조건은 보여 주기만(수락은 앱이 terms-2로 한 번),
; 바탕화면 바로가기(기본 켬)·시작 메뉴, 제거해도 기록·설정은 남김, 같은 AppId 갱신, 낮은 버전 덮어쓰기 막음,
; 실행 중이면 자동으로 닫지 않고 멈춤 (설치: 종료 코드 7, 제거: 0이 아닌 종료 코드).

#define AppName "ClutchLink"
#define AppGuid "F0D20969-296C-4483-ABAF-37CA7EFEA358"
#define CompilerPin "6.4.3"

#if Ver != EncodeVer(6, 4, 3, 0)
  #error Inno Setup 6.4.3 컴파일러로만 만든다 (build/installer/README.md)
#endif
#ifndef AppVersion
  #error /DAppVersion=x.y.z 가 필요하다
#endif
#ifndef Stage
  #error /DStage=입력 폴더 가 필요하다
#endif
#ifndef OutDir
  #error /DOutDir=출력 폴더 가 필요하다
#endif

[Setup]
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppPublisherURL=https://github.com/Ow-wL/NetPulse
AppSupportURL=https://github.com/Ow-wL/NetPulse/issues
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription={#AppName} 설치
VersionInfoCompany={#AppName}
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=no
DisableWelcomePage=no
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22621
InfoBeforeFile={#Stage}\setup-terms.txt
CloseApplications=no
RestartApplications=no
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\ClutchLink.exe
SetupIconFile=..\..\src\NetPulse.App\Assets\ClutchLink.ico
OutputDir={#OutDir}
OutputBaseFilename={#AppName}-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; 마법사 그림 (환영·마침 화면 왼쪽, 안쪽 화면 오른쪽 위). 화면 배율별 크기, 만든 방법은 README "마법사 그림". 제거 창은 SetupIconFile 아이콘
WizardImageFile=images\wizard-164x314.bmp,images\wizard-202x386.bmp,images\wizard-240x459.bmp,images\wizard-290x556.bmp,images\wizard-315x604.bmp,images\wizard-366x700.bmp,images\wizard-416x797.bmp
WizardSmallImageFile=images\wizard-small-58x58.bmp,images\wizard-small-71x71.bmp,images\wizard-small-85x85.bmp,images\wizard-small-103x103.bmp,images\wizard-small-112x112.bmp,images\wizard-small-129x129.bmp,images\wizard-small-147x147.bmp
SetupLogging=yes
ShowLanguageDialog=no
LanguageDetectionMethod=none
AllowNoIcons=no

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Messages]
korean.InfoBeforeLabel=설치하기 전에 {#AppName} 사용 조건을 확인하세요.
korean.InfoBeforeClickLabel=동의는 여기서 받지 않습니다. {#AppName}를 처음 실행할 때 앱에서 한 번 받습니다. 계속하려면 [다음]을 누르세요.

[Tasks]
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "바로가기:"

[Files]
Source: "{#Stage}\ClutchLink.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\TERMS.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\읽어보기.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\도움말.html"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\ClutchLink.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\ClutchLink.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\ClutchLink.exe"; Description: "{#AppName} 실행"; Flags: nowait postinstall skipifsilent

[Code]
#include "inuse.iss"

function AppExe: String;
begin
  Result := ExpandConstant('{app}\ClutchLink.exe');
end;

{ 실행 중이 아니면 True. 대화형이면 종료를 안내하고 다시 확인한다. 조용한 실행은 대화상자 없이 기록만 남긴다 }
function NotRunning(Silent: Boolean; var Why: String): Boolean;
var
  N: Integer;
  Detail: String;
begin
  Result := False;
  repeat
    N := UsersOf(AppExe, Detail);
    if N = 0 then
    begin
      Log('사용 중 검사: 사용하는 프로세스 없음');
      Result := True;
      Exit;
    end;
    if N < 0 then
      Why := '{#AppName}가 실행 중인지 확인하지 못했습니다 (' + Detail + ').'
    else
      Why := '{#AppName}가 실행 중입니다 (' + Detail + ').';
    Log('사용 중 검사: ' + Why);
    if Silent then Exit;
  until MsgBox(Why + #13#10#13#10 + '{#AppName}를 종료한 뒤 [다시 시도]를 누르세요. 측정 중이면 측정을 마친 뒤 알림 영역(트레이) 아이콘에서 종료하세요.',
    mbError, MB_RETRYCANCEL) <> IDRETRY;
end;

{ 점으로 나눈 버전의 앞 조각 (없으면 0) }
function TakePart(var S: String): Integer;
var
  P: Integer;
begin
  P := Pos('.', S);
  if P = 0 then
  begin
    Result := StrToIntDef(S, 0);
    S := '';
  end
  else
  begin
    Result := StrToIntDef(Copy(S, 1, P - 1), 0);
    S := Copy(S, P + 1, Length(S));
  end;
end;

function CompareVersions(A, B: String): Integer;
var
  I, X, Y: Integer;
begin
  Result := 0;
  for I := 1 to 4 do
  begin
    X := TakePart(A);
    Y := TakePart(B);
    if X < Y then
    begin
      Result := -1;
      Exit;
    end;
    if X > Y then
    begin
      Result := 1;
      Exit;
    end;
  end;
end;

function InstalledVersion: String;
begin
  if not RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#AppGuid}' + '}_is1', 'DisplayVersion', Result) then
    Result := '';
end;

{ 낮은 버전이 높은 버전을 덮어쓰지 않는다 (설계 B2). 같은 버전은 복구 설치 }
function InitializeSetup: Boolean;
var
  Installed: String;
begin
  Result := True;
  Installed := InstalledVersion;
  Log('설치된 버전: ' + Installed + ', 이 설치 파일: {#AppVersion}');
  if (Installed <> '') and (CompareVersions(Installed, '{#AppVersion}') > 0) then
  begin
    Log('낮은 버전 설치를 거부했습니다.');
    if not WizardSilent then
      MsgBox('이미 더 새 버전의 {#AppName}가 설치되어 있습니다 (설치된 버전 ' + Installed + ', 이 설치 파일 {#AppVersion}). 낮은 버전으로 바꾸지 않습니다.', mbError, MB_OK);
    Result := False;
  end;
end;

{ 갱신·복구 설치: 최종 설치 경로가 정해진 뒤, 파일을 바꾸기 직전에 (설계 B3). 실패하면 조용한 실행은 종료 코드 7 }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Why: String;
begin
  Result := '';
  if not FileExists(AppExe) then Exit;
  if not NotRunning(WizardSilent, Why) then Result := Why;
end;

{ 제거: 실행 중이면 멈춘다 (0이 아닌 종료 코드). 기록·설정(사용자 데이터 폴더)은 설치 폴더 밖이라 지우지 않는다 }
function InitializeUninstall: Boolean;
var
  Why: String;
begin
  Result := NotRunning(UninstallSilent, Why);
end;
