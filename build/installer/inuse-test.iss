; 사용 중 검사 시험 (M13 설계 B3). 설치하지 않는다: 초기화에서 검사 결과만 파일에 쓰고 설치를 멈춘다 (종료 코드 1이 정상).
;   build/installer-test.ps1이 컴파일해 /CHECK=검사할 파일 /RESULT=결과 파일 로 실행한다 (/VERYSILENT).
#ifndef OutDir
  #error /DOutDir=출력 폴더 가 필요하다
#endif

[Setup]
AppId=ClutchLink-InUseTest
AppName=ClutchLink 사용 중 검사 시험
AppVersion=0
PrivilegesRequired=lowest
CreateAppDir=no
Uninstallable=no
OutputDir={#OutDir}
OutputBaseFilename=inuse-test
ShowLanguageDialog=no

[Code]
#include "inuse.iss"

function InitializeSetup: Boolean;
var
  N: Integer;
  Detail: String;
begin
  N := UsersOf(ExpandConstant('{param:CHECK}'), Detail);
  SaveStringToFile(ExpandConstant('{param:RESULT}'), IntToStr(N) + '|' + Detail, False);
  Result := False;
end;
