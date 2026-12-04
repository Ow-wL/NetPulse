# ClutchLink

ClutchLink(이전 이름: NetPulse)는 Windows 11에서 **게임하는 동안 인터넷 연결을 기록하고, 렉·끊김이 어디서 생겼는지 근거를 모아 보여 주는** 앱입니다.
측정을 켜 두면 공유기와 인터넷 쪽 대상까지 여러 곳을 1초마다 재고, 끊김이 생기면 그 순간의 근거(응답, 경로, 링크 상태)를 기록합니다.
통신사·게임 고객지원 등에 보낼 리포트도 만들 수 있습니다.

**지금 할 수 있는 것과 없는 것**: 게임별 점검은 아직 없습니다. 공유기와 인터넷 쪽 대상(기본 3곳)까지의 응답을 1초마다 재며, **게임 서버까지의 응답은 재지 않습니다.** 그래서 "게임 서버만 느린" 문제는 가릴 수 없고, 내 PC·공유기·인터넷 쪽에 문제가 있었는지를 근거와 함께 보여 줍니다.

![측정 중인 홈 화면](docs/images/home.webp)

## 주요 기능

- **게임하는 동안 기록**: 공유기·인터넷 쪽 대상에 1초마다 Ping(또는 TCP 포트)을 보내 응답 없음과 지연을 겹친 타임라인으로 보여 줍니다. 처음 실행하면 연결을 확인해 측정 대상을 제안합니다.
- **렉 순간 표시와 메모**: 렉·끊김을 느낀 순간을 버튼 하나로 표시하고 메모를 남깁니다. 나중에 기록에서 그 순간으로 바로 갑니다.
- **끊김 판정**: 끊김마다 어느 구간(내 PC·공유기·인터넷 쪽)을 먼저 확인할지 관측한 근거와 함께 보여 줍니다. 단정하지 않고 근거 상태를 함께 적습니다.
- **Wi‑Fi 신호**: 무선이면 신호 품질을 함께 기록합니다. 위치 권한이 필요 없는 정보만 읽고, 네트워크 이름(SSID)은 기록하지 않습니다.
- **지금 짧게 확인 (빠른 진단)**: 어댑터, 공유기, 외부 연결, DNS, HTTPS, 네트워크 로그인, 링크 상태를 1분 안에 단계별로 확인합니다.
- **기록과 리포트**: 지난 측정을 다시 열고 비교합니다. 측정 하나를 HTML 파일 하나로 내보내고, 기본으로 주소 같은 식별 정보를 가립니다.
- **상주**: 측정 중에 창을 닫으면 알림 영역(트레이)에서 계속 재고, 끊기면 알림으로 알려 줍니다.
- **보기**: 글자 크기 3단계(보통·크게·아주 크게, Windows 텍스트 크기도 따름), 다크·라이트, 고대비·효과 줄이기·움직임 줄이기, 키보드 조작, 배율 150%.
- **도움말**: 앱의 도움말 단추로 인터넷 없이 [사용 설명서](docs/guide/README.md)를 엽니다.

| 측정 | 진단 |
| --- | --- |
| ![측정 화면의 타임라인](docs/images/measure.webp) | ![빠른 진단 결과](docs/images/diagnose.webp) |
| **기록** | **리포트** |
| ![기록 상세](docs/images/records.webp) | ![리포트 미리 보기](docs/images/report.webp) |
| **라이트 테마** | **설정** |
| ![라이트 테마의 홈 화면](docs/images/home-light.webp) | ![설정의 정보 카드](docs/images/settings.webp) |

화면 캡처는 모두 데모 모드(합성 데이터)에서 찍었습니다. 지금 캡처는 이전 이름(NetPulse) 때 화면이며 다음 릴리스에서 새로 찍습니다.

## 받기와 실행

[Releases](https://github.com/Ow-wL/NetPulse/releases)에서 아래 중 하나를 받습니다. 모두 같은 앱입니다.

| 파일 | 이럴 때 |
| --- | --- |
| `ClutchLink-<버전>-setup.exe` | 보통 이것. 설치하면 시작 메뉴와 바탕화면에 바로가기가 생깁니다 (관리자 권한 없이 내 사용자 폴더에 설치) |
| `ClutchLink-<버전>-win-x64.zip` | 설치하지 않고 쓸 때. 압축을 풀고 `ClutchLink.exe` 실행 |
| `ClutchLink-<버전>-win-x64.exe` | 파일 하나만 옮겨 쓸 때 (오프라인 도움말 파일은 없음) |

- 요구 사항: Windows 11 (x64, 22H2 이상). 다른 런타임을 따로 설치할 필요가 없습니다.
- 처음 실행할 때 **사용 조건**에 동의해야 합니다 (아래 "라이선스").
- 코드 서명이 없어 파란 "Windows의 PC 보호" 창이 나올 수 있습니다. 창 안의 **추가 정보** 글자를 누르면 아래에 **실행** 단추가 생깁니다.
- Windows 11의 "스마트 앱 컨트롤"이 켜진 PC에서는 **실행** 단추 없이 막힐 수 있습니다. 그 PC에서는 지금 판을 실행할 수 없습니다.
- 1.1.0부터 새 판 알림이 있습니다. 처음 실행할 때 받을지 묻고, 켜면 하루에 한 번쯤 GitHub에서 새 판을 확인합니다(IP 주소와 판 번호가 전달됨, 측정 기록은 보내지 않음). 설치판은 앱 안의 [업데이트]로 받아 설치할 수 있고, 포터블(zip·단일 exe)은 알림과 릴리스 페이지 안내만 합니다.
- 받은 파일은 같은 Release의 `SHA256SUMS.txt`로 확인할 수 있습니다.
- 인터넷이 아예 안 되는 PC에서는 받을 수 없습니다. 미리 받아 두거나 다른 기기로 받아 옮기세요: [미리 받아 두기](docs/guide/offline-download.md).
- 설치판 제거: Windows 설정 → 앱 → 설치된 앱. 측정 기록과 설정은 남습니다.

### NetPulse를 쓰던 PC라면

ClutchLink를 처음 실행하고 사용 조건에 동의하면 NetPulse의 설정·측정 설정·진단 기록을 이어받습니다. NetPulse의 옛 기록은 읽기 전용으로 목록에 보입니다(열기·비교·리포트는 되고, 메모 고치기·옮기기는 안 됨). NetPulse 폴더는 지우거나 고치지 않습니다. NetPulse 0.9.0·1.0.0은 Releases에 그대로 둡니다.

### 알려진 문제 (NetPulse 1.0.0에서 관측)

- 일부 금융 보안 프로그램(예: RaonSecure TouchEn nxWeb)이 설치된 PC에서 앱이 시작 직후 꺼진 일이 있습니다 (예외 코드 0xc0000005).
  그 PC에서는 여러 금융 보안 프로그램을 함께 지우고 재부팅한 뒤 정상 실행을 확인했습니다. 다시 재현하지 못해 원인은 아직 확인하지 못했습니다.
  같은 일이 생기면 이슈로 알려 주세요. 앱은 시작 단계를 `%LOCALAPPDATA%\ClutchLink\startup-trace.jsonl`에 남깁니다(단계 이름과 시각만). 그 파일을 함께 보내 주시면 원인을 찾는 데 도움이 됩니다.

## 사용 설명서

[docs/guide](docs/guide/README.md): 시작하기, 지금 짧게 확인하기, 게임하는 동안 기록하기, 끊긴 기록 보내기, 결과 읽는 법(렉 종류별로 가릴 수 있는 것), 문제 해결, 자주 묻는 질문. 같은 내용이 zip·설치판의 `도움말.html`에 들어 있습니다.

## 개인정보

- 기록과 설정은 이 PC에만 저장됩니다 (`%LOCALAPPDATA%\ClutchLink`, 기록 위치는 설정에서 바꿀 수 있음).
- 관리자 권한을 요청하지 않고 네트워크 설정을 바꾸지 않습니다. DNS 캐시 비우기는 확인한 뒤에만 합니다.
- 리포트는 내보낼 때만 파일로 만들어지고, 기본으로 주소·어댑터 이름 같은 식별 정보를 가립니다.

## 직접 빌드

필요한 것: Windows 11, `global.json`에 적힌 .NET SDK, 설치 파일을 만들 [Inno Setup](https://jrsoftware.org/isinfo.php) 6.4.3 ([build/installer](build/installer/README.md)).

```powershell
git clone https://github.com/Ow-wL/NetPulse.git
cd NetPulse
./build/build.ps1
```

복원 → 빌드 → 로직·통합 시험 → 단일 파일 배포 → 고지·경로 검사 → 묶기(도움말·설치 파일 포함) 순서로 돌고, 결과는 `artifacts/<커밋 앞 10자리>/release/`에 생깁니다.

| 파일 | 내용 |
| --- | --- |
| `ClutchLink-<버전>-win-x64.zip` | `ClutchLink.exe`, `LICENSE.txt`, `TERMS.txt`, `THIRD-PARTY-NOTICES.txt`, `읽어보기.txt`, `도움말.html` |
| `ClutchLink-<버전>-win-x64.exe` | zip 안과 같은 exe |
| `ClutchLink-<버전>-setup.exe` | 설치 파일 (zip 안 파일 6개를 설치) |
| `SHA256SUMS.txt` | 세 파일의 SHA-256 |
| `release.json` | 버전, 원본 커밋, 파일 해시, 설치 파일 입력 |

## 개발

- 구조: `src/NetPulse.Core`(측정·판정·기록), `src/NetPulse.Platform`(Windows 연동), `src/NetPulse.Design`(디자인 토큰·설정), `src/NetPulse.App`(WinUI 3 앱, 실행 파일 `ClutchLink.exe`). 코드 이름공간과 기록 형식 ID는 이전 이름(NetPulse)을 그대로 씁니다.
- 로직 시험: `dotnet test --project tests/NetPulse.Core.Tests` (Design·Platform도 같은 방식). CI가 `build/build.ps1`을 돌립니다.
- UI 시험: `./build/build.ps1 -Gate` 뒤 `./build/ui-test.ps1 -Artifacts artifacts/<sha10>` (PC 화면을 쓰므로 실행 중에는 PC를 쓰지 않습니다).
- 설치 시험: `./build/installer-test.ps1 -Artifacts artifacts/<sha10>` (설치·제거하고 끝에 정리합니다).
- 데모 모드: `ClutchLink.exe --demo steady` (합성 데이터로 실제 네트워크 없이 화면을 봅니다).
- 개발 기록: [`docs/loop-plan.md`](docs/loop-plan.md), [`docs/loop/STATE.md`](docs/loop/STATE.md), [`docs/loop/DECISIONS.md`](docs/loop/DECISIONS.md).

## 라이선스

- ClutchLink의 코드와 문서는 [MIT 라이선스](LICENSE)입니다. Copyright (c) 2026 Ow-wL
- 배포 파일에는 Microsoft Windows App SDK, .NET 런타임 같은 제3자 구성요소가 들어 있고, 각자의 조건이 적용됩니다: [제3자 고지](src/NetPulse.App/Legal/THIRD-PARTY-NOTICES.txt).
- 그래서 앱을 쓰거나 다시 배포하려면 [사용 조건](src/NetPulse.App/Legal/TERMS.txt)에 동의해야 합니다. 다시 배포할 때는 사용 조건, LICENSE, 제3자 고지를 함께 전해야 합니다.
- 내장한 Pretendard 1.3.9 글꼴은 [SIL Open Font License](assets/fonts/OFL-Pretendard.txt)입니다.
- 설치 파일은 [Inno Setup](https://jrsoftware.org/isinfo.php)(Inno Setup License)으로 만듭니다. 설치 프로그램 안의 Inno Setup 저작권 표시는 그대로 둡니다.
