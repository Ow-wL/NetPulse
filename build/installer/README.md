# 설치 프로그램 (Inno Setup)

M13 설계 B. `build/build.ps1`이 단일 파일 exe를 만든 뒤 같은 입력(zip 항목 5개)으로 `ClutchLink-{버전}-setup.exe`를 컴파일한다.
직접 컴파일하지 않는다 (입력·출력·버전을 `/D`로 받는다).

| 파일 | 내용 |
| --- | --- |
| `ClutchLink.iss` | 설치 스크립트. 사용자별 설치(관리자 권한 없음, `%LOCALAPPDATA%\Programs\ClutchLink`), Windows 11 22621 이상 x64, 한국어 마법사, 사용 조건 보기(수락은 앱), 바탕화면 바로가기(기본 켬)·시작 메뉴, 제거해도 기록·설정 남김, 낮은 버전 덮어쓰기 막음, 실행 중이면 멈춤 |
| `inuse.iss` | 설치 위치 exe 사용 검사 (Windows 재시작 관리자). 설치 스크립트와 시험 스크립트가 함께 쓴다 |
| `inuse-test.iss` | 사용 중 검사만 시험하는 설치 파일 (설치하지 않음: 결과를 파일에 쓰고 멈춘다) |

## 컴파일러

- **Inno Setup 6.4.3 고정.** 스크립트가 다른 판이면 `#error`로 멈춘다. 판을 올릴 때는 이 문서, `build/common.ps1`의 `InnoPin`, 스크립트의 `#if Ver`, CI 단계를 함께 바꾼다.
- 빌드 PC: 기본 위치(`Program Files (x86)\Inno Setup 6`)에 설치. 다른 곳이면 환경 변수 `CLUTCHLINK_ISCC`에 `ISCC.exe` 경로.
- CI: `choco install innosetup --version 6.4.3 --allow-downgrade` (`.github/workflows/ci.yml`).
- 라이선스: Inno Setup License — 상업 용도를 포함해 무료로 쓰고 재배포할 수 있고, 저작권 표시·웹 주소를 유지해야 한다 (설치기 정보 창에 그대로 있다). 상업 사용자는 라이선스 구매를 요청받는다 (ClutchLink는 무료·MIT라 해당 없음, DECISIONS).

## 고정 값

- AppId `{F0D20969-296C-4483-ABAF-37CA7EFEA358}`: 갱신·제거 등록 키. **바꾸지 않는다** (바꾸면 이전 설치를 갱신하지 못하고 둘이 따로 설치된다).

## 종료 코드 (조용한 실행)

| 경우 | 코드 |
| --- | --- |
| 설치·복구 성공 | 0 |
| 더 새 버전이 설치돼 있음 (초기화 거부) | 1 |
| 갱신·복구인데 설치된 ClutchLink가 실행 중 (또는 검사 실패) | 7 |
| 제거인데 실행 중 | 0이 아님 |

## 시험

`build/installer-test.ps1 -Artifacts artifacts/<SHA 앞 10자리>` (노트북, 지금 계정, 끝에 정리). 대화형 마법사와 오프라인 첫 실행은 `docs/loop/m13/installer-checklist.md`.
