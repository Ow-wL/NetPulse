{ 설치 위치 exe 사용 검사 (M13 설계 B3): Windows 재시작 관리자로 그 파일을 쓰는 프로세스를 센다.
  ClutchLink.iss와 사용 중 검사 시험(build/installer/inuse-test.iss)이 함께 쓴다. }

const
  ErrorMoreData = 234;
  ProcInfoChars = 334;   { sizeof(RM_PROCESS_INFO) = 668바이트 = 334 UTF-16 글자 }
  ProcInfoSlots = 16;
  RmService = 3;         { RM_APP_TYPE }
  RmCritical = 1000;

{ Windows 재시작 관리자 (설계 B3): 설치 위치의 exe를 쓰는 프로세스를 단일 실행 잠금과 따로 본다 }
function RmStartSession(out SessionHandle: DWORD; Flags: DWORD; SessionKey: String): DWORD;
  external 'RmStartSession@rstrtmgr.dll stdcall';
function RmRegisterResources(SessionHandle: DWORD; FileCount: UINT; var FileNames: Longint;
  AppCount: UINT; Apps: Longint; ServiceCount: UINT; Services: Longint): DWORD;
  external 'RmRegisterResources@rstrtmgr.dll stdcall';
function RmGetList(SessionHandle: DWORD; out Needed: UINT; var Count: UINT; Infos: String; out Reasons: DWORD): DWORD;
  external 'RmGetList@rstrtmgr.dll stdcall';
function RmEndSession(SessionHandle: DWORD): DWORD;
  external 'RmEndSession@rstrtmgr.dll stdcall';

{ 그 파일을 쓰는 프로세스 수 (서비스 제외). 검사 자체가 실패하면 -1. Detail: 프로세스 번호·이름 또는 실패한 호출 }
function UsersOf(const Path: String; var Detail: String): Integer;
var
  Session, Reasons, Res: DWORD;
  Key, FileName, Infos, Name: String;
  FilePtr: Longint;
  Needed, Count: UINT;
  I, J, Base, Found, AppType: Integer;
begin
  Result := -1;
  Detail := '';
  Key := StringOfChar(#0, 64);
  Res := RmStartSession(Session, 0, Key);
  if Res <> 0 then
  begin
    Detail := 'RmStartSession ' + IntToStr(Res);
    Exit;
  end;
  try
    FileName := Path;
    FilePtr := CastStringToInteger(FileName);
    Res := RmRegisterResources(Session, 1, FilePtr, 0, 0, 0, 0);
    if Res <> 0 then
    begin
      Detail := 'RmRegisterResources ' + IntToStr(Res);
      Exit;
    end;
    Count := ProcInfoSlots;
    Infos := StringOfChar(#0, ProcInfoSlots * ProcInfoChars);
    Res := RmGetList(Session, Needed, Count, Infos, Reasons);
    if Res = ErrorMoreData then
    begin
      Result := Needed;
      Detail := IntToStr(Needed) + '개 프로세스';
      Exit;
    end;
    if Res <> 0 then
    begin
      Detail := 'RmGetList ' + IntToStr(Res);
      Exit;
    end;
    Found := Count;   { UINT에서 1을 빼면 0일 때 넘친다: 정수로 옮긴 뒤 센다 }
    Result := 0;
    for I := 0 to Found - 1 do
    begin
      Base := I * ProcInfoChars;
      Name := '';
      J := Base + 7;
      while (J <= Base + 6 + 256) and (Infos[J] <> #0) do
      begin
        Name := Name + Infos[J];
        J := J + 1;
      end;
      { 서비스·시스템 핵심 프로세스는 세지 않는다 (M13 노트북 확인: 설치 직후 '프로그램 호환성 관리자' 서비스가
        새 exe를 잠깐 열어 복구 설치가 '실행 중'으로 멈췄다). ClutchLink는 서비스로 돌지 않는다.
        ApplicationType은 RM_PROCESS_INFO의 327번째 글자 (프로세스 6 + 이름 256 + 서비스 이름 64 글자 뒤) }
      AppType := Ord(Infos[Base + 327]) + Ord(Infos[Base + 328]) * 65536;
      if Detail <> '' then Detail := Detail + ', ';
      Detail := Detail + Name + ' #' + IntToStr(Ord(Infos[Base + 1]) + Ord(Infos[Base + 2]) * 65536);
      if (AppType = RmService) or (AppType = RmCritical) then
        Detail := Detail + ' (서비스라 세지 않음)'
      else
        Result := Result + 1;
    end;
  finally
    RmEndSession(Session);
  end;
end;
