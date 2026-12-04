# 설치 프로그램 (Inno Setup)

M13 설계 B. `build/build.ps1`이 단일 파일 exe를 만든 뒤 같은 입력(zip 항목 5개)으로 `ClutchLink-{버전}-setup.exe`를 컴파일한다.
직접 컴파일하지 않는다 (입력·출력·버전을 `/D`로 받는다).

| 파일 | 내용 |
| --- | --- |
| `ClutchLink.iss` | 설치 스크립트. 사용자별 설치(관리자 권한 없음, `%LOCALAPPDATA%\Programs\ClutchLink`), Windows 11 22621 이상 x64, 한국어 마법사, 사용 조건 보기(수락은 앱), 바탕화면 바로가기(기본 켬)·시작 메뉴, 제거해도 기록·설정 남김, 낮은 버전 덮어쓰기 막음, 실행 중이면 멈춤 |
| `inuse.iss` | 설치 위치 exe 사용 검사 (Windows 재시작 관리자). 설치 스크립트와 시험 스크립트가 함께 쓴다 |
| `inuse-test.iss` | 사용 중 검사만 시험하는 설치 파일 (설치하지 않음: 결과를 파일에 쓰고 멈춘다) |
| `images/` | 마법사 그림 BMP (큰 그림 7개·작은 그림 7개, 화면 배율별). 아래 "마법사 그림" |
| `wizard-images.py` | 마법사 그림을 만드는 스크립트 (빌드에서 안 돌림) |

## 컴파일러

- **Inno Setup 6.4.3 고정.** 스크립트가 다른 판이면 `#error`로 멈춘다. 판을 올릴 때는 이 문서, `build/common.ps1`의 `InnoPin`, 스크립트의 `#if Ver`, CI 단계를 함께 바꾼다.
- 빌드 PC: 기본 위치(`Program Files (x86)\Inno Setup 6`)에 설치. 다른 곳이면 환경 변수 `CLUTCHLINK_ISCC`에 `ISCC.exe` 경로.
- 받는 곳: 6.4.3은 제작사 사이트·winget·Chocolatey에 없다 (2026-11-23 확인). 공식 GitHub 릴리스 [`jrsoftware/issrc` `is-6_4_3`](https://github.com/jrsoftware/issrc/releases/tag/is-6_4_3)의 `innosetup-6.4.3.exe`를 쓴다.
  - 설치 파일 SHA256 `F3C42116542C4CC57263C5BA6C4FEABFC49FE771F2F98A79D2F7628B8762723B` (GitHub가 밝힌 값과 같음), 6,454,616바이트, Authenticode 서명 유효.
  - 설치된 `ISCC.exe` SHA256 `8A430B74FD1ECEF5651F514A62B5341B0C65E1A53FFE5BA33CC26CF57E67029F` (파일 판 정보가 0.0.0.0이라 판 확인은 해시로).
- CI: 위 파일을 받아 SHA256과 서명을 확인하고, 포터블 모드(`/PORTABLE=1 /CURRENTUSER`, 별도 AppId·제거 등록 없음)로 임시 폴더에 설치한다. 그 폴더의 `ISCC.exe` 해시를 확인해 `CLUTCHLINK_ISCC`로 가리킨다. 실행기에 미리 있는 Inno Setup은 건드리지 않는다 (`.github/workflows/ci.yml`, GPT 검토 반영). 실행기에서 실제로 돌려 보는 것은 PR CI에서 처음 확인한다.
- 라이선스: Inno Setup License — 상업 용도를 포함해 무료로 쓰고 재배포할 수 있고, 저작권 표시·웹 주소를 유지해야 한다 (설치기 정보 창에 그대로 있다). 상업 사용자는 라이선스 구매를 요청받는다 (ClutchLink는 무료·MIT라 해당 없음, DECISIONS).

## 마법사 그림

- 환영·마침 화면 왼쪽의 큰 그림(`WizardImageFile`)과 안쪽 화면 오른쪽 위의 작은 그림(`WizardSmallImageFile`, 정사각형). 제거 진행 창은 그림 대신 설치 파일 아이콘(`SetupIconFile` = 앱 ICO)을 쓴다. 앱 아이콘(`src/NetPulse.App/Assets/ClutchLink.ico`)과 앱 화면과 같은 어두운 배경·오로라 빛·유리 판.
- Inno Setup 6.4.3 도움말의 그림 영역 크기 7가지씩 (기본 글꼴 기준 100~250%: 큰 그림 164×314~416×797, 작은 그림 58×58~147×147). 마법사가 가장 맞는 것을 골라 비율을 지켜 맞춘다.
- 바꿀 때: `python build/installer/wizard-images.py` (Python 3 + Pillow, Windows 글꼴 Segoe UI Semibold·맑은 고딕). 같은 입력이면 같은 바이트. 나온 BMP를 커밋한다. 빌드는 커밋된 BMP만 쓴다.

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
