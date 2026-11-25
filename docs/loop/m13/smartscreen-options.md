# SmartScreen("Windows의 PC 보호") 대책 후보 (결정 자료)

근거: 과제 시험 1 ("컴퓨터를 잘 모르는 사람은 [실행] 단추를 찾기 어렵다"), GPT 검토 `.loop/reviews/m13-direction-r1-answer.md` 6절, 공식 문서 확인(2026-11-23, 하위 에이전트가 페이지를 읽어 인용, 아래 출처). **확인한 것**과 **확인하지 못한 것**을 나눠 적는다.

## 확인한 사실

- **Store 배포 앱은 SmartScreen 다운로드 경고를 받지 않는다**: "Store-distributed apps are signed by a Microsoft certificate and are never subject to SmartScreen download warnings." ([SmartScreen 평판](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation))
- **직접 받는 파일은 서명해도 바로 경고가 사라지지 않는다**: OV·EV 인증서 모두 평판이 쌓일 때까지 "인식할 수 없는 앱"으로 경고하고 게시자 이름만 보인다. "EV certificates no longer bypass SmartScreen." 평판에는 "몇 주와 넓은 사용자층의 수백 번 정상 설치"가 걸릴 수 있고 정확한 기준은 없다. (같은 문서)
- Windows 11 **스마트 앱 컨트롤**은 평판 없는 서명 안 된 파일을 막을 수 있다 (같은 문서). 켜 둔 PC에서는 설명만으로는 실행하지 못할 수 있다.
- **Microsoft Store 개인 개발자 등록은 무료**, 전 세계 약 200개 시장, 정부 발급 신분증과 셀피로 신원 확인 ([Windows 개발자 블로그 2025-09-10](https://blogs.windows.com/windowsdeveloper/2025/09/10/free-developer-registration-for-individual-developers-on-microsoft-store/)). 한국이 목록에 명시돼 있지는 않다.
- **MSIX로 패키지하면 AppData 쓰기가 기본으로 가상화된다**: `%LOCALAPPDATA%` 아래 새로 만든 파일·폴더는 패키지 전용 위치로 돌려지고 앱을 지우면 함께 지워진다. 기존(비패키지 앱이 만든) 파일은 열 때 실제 위치로 떨어져 읽을 수 있다. 끄려면 `desktop6:FileSystemWriteVirtualization` 또는 `virtualization:ExcludedDirectories`와 제한 기능 `unvirtualizedResources`가 필요하다 ([유연한 가상화](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization), [패키지된 데스크톱 앱의 내부](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-behind-the-scenes)).

## 확인하지 못한 것

- 한국 거주 개인이 Store 등록을 끝까지 마칠 수 있는지 (해 보지 않음).
- `unvirtualizedResources` 제한 기능을 Store 심사가 받아 주는지.
- 개인 명의 코드 서명 인증서의 한국 발급 가능 여부와 총비용 (SSL.com IV 1년 $129 표시는 GPT 조사, 클라우드 서명·토큰 비용 별도). Azure Artifact Signing은 개인이면 미국·캐나다만 (GPT 조사).

## 후보

| | 경고 | 비용·조건 | ClutchLink에 미치는 영향 |
| --- | --- | --- | --- |
| **1. 지금처럼 (서명 없음) + 설명** | 계속 뜸. 스마트 앱 컨트롤 PC에서는 막힐 수 있음 | 없음 | M13에서 한 것: 설명서·읽어보기·README에 [추가 정보] → [실행] 단계 |
| **2. 코드 서명 인증서** | 게시자 이름은 보이지만 평판이 쌓일 때까지 경고 | 매년 인증서 비용, 발급 절차(개인 신원), 서명 도구·키 보관 | 앱 exe·설치 파일 서명을 빌드에 넣음. 해시 계약(무설치 exe = 설치된 exe)은 서명 뒤 파일로 맞춤 |
| **3. Microsoft Store (MSIX)** | 없음 (Store에서 설치할 때) | 등록 무료(신원 확인), 심사, 패키지 작업 | 별도 MSIX 패키지. AppData 가상화 때문에 Store판과 GitHub판이 서로 다른 데이터 위치를 쓰게 될 수 있음 (끄려면 제한 기능). 단일 실행·트레이·ICMP 측정이 패키지에서 그대로 되는지 검증 필요. GitHub 무설치·설치판은 그대로 경고 |
| **4. Store에 설치 파일(EXE) 제출** | Store 경로에서는 없음 | 설치 파일을 Microsoft 신뢰 루트 인증서로 서명해야 함 (2의 비용) | 지금 Inno 설치기를 쓸 수 있으나 심사 적합성 미확인 |

## 추천 (Claude)

- **M13**: 1 (설명) 그대로. 공개 문서에 스마트 앱 컨트롤 PC에서는 실행이 막힐 수 있다는 한 줄을 더한다.
- **다음 마일스톤 후보**: 3 (Store MSIX)을 작은 검증으로 먼저 본다 — 비용이 없고 경고가 사라지는 유일한 길이다. 검증 항목: 한국 개인 등록, 패키지에서 측정(ICMP)·트레이·단일 실행, AppData 위치(가상화를 끌지, Store판 데이터를 따로 둘지), 심사.
- 2는 Store가 막히면 다시 본다 (돈이 들고, 바로 경고가 사라지지 않는다).

결정은 사용자에게: M13 공개 조건과 함께 묻는다.

## 사용자 결정 (2026-11-26)

- M13: **1 (설명만)**. 설명서·읽어보기·README·문제 해결에 스마트 앱 컨트롤 PC에서는 막힐 수 있다는 줄을 더했다.
- Store(MSIX) 가능성 확인: **하지 않음**. 코드 서명도 이번에는 하지 않는다. GitHub 배포는 계속 경고가 뜬다.
