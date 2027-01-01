# QA 환경 운영안

PRIVON의 실기기 QA를 안전하고 반복 가능하게 하기 위한 운영안이다. 새로운 하네스를 만들지 않는다. 기존 테스트, Windows 기본 기능,
그리고 작은 보조 스크립트(`tools/qa-stage.ps1` 전달, `tools/qa-verify.ps1` 전달물 검증, `tools/qa-env-check.ps1` 환경 점검·프로세스 등록/정리, `tools/qa-ui.ps1` 입력 가드·이어 하기, `tools/qa-ui-probe.ps1` 가드 확인, `tools/qa-review.ps1` 돌아온 결과의 읽기 전용 대조)만 쓴다. 이 문서는 출시 승인이나 Gate 면제가 아니다.

## 1. 원칙

- 개발 계정(본계정)과 QA 계정(`onall-dev`)은 분리된 Windows 계정이다. QA 계정은 본계정의 파일에 접근할 수 없고, 접근을 시도하지 않는다.
- QA는 **합성 데이터만** 쓴다. 실제 로그인된 브라우저·AI 서비스·메일·계정 정보는 쓰지 않는다. 안전한 테스트 계정이 준비되지 않은 경로는
  `BLOCKED`로 기록하며, 실제 계정으로 대신하지 않는다.
- UNKNOWN을 OFF/PASS로 보지 않는다. 증거가 없으면 `BLOCKED` 또는 `NOT_RUN`이다.
- 관리자 권한 확대, 서비스 중지, 비밀번호 입력, 브라우저 프로필·계정 파일 열람은 하지 않는다.
- **QA는 Windows가 실제로 쓰는 화면에서 한다**(§1-1). 확인하기 전에는 저장소·자동 시작·대상 앱 시험을 하지 않는다.

## 1-1. 실행 환경 확인 (가장 먼저)

Windows 패키지(MSIX)로 설치된 앱에서 연 셸은, 셸 자신은 패키지가 아니어도 레지스트리와 `%LOCALAPPDATA%`가 Windows와 다른 화면일 수 있다.
그 안에서 실행한 PRIVON은 Windows가 읽지 않는 곳에 쓴다. 0.4.9 QA에서 실제로 일어났다: QA 셸이 본 Run 키에는 탐색기가 실행한 PRIVON의 값이 없었고,
저장소 폴더 목록도 일반 PowerShell과 달랐다.

1. QA AI는 **시작 메뉴에서 연 Windows PowerShell** 등 패키지 밖의 경로에서 시작한다.
2. 그 셸에서 `tools\qa-env-check.ps1 -VerifyView`를 먼저 실행한다. 부모 프로세스 중 패키지가 있으면 실패하고, 없으면 임시 표식(HKCU 키와
   `%LOCALAPPDATA%` 파일)을 쓰고 WMI로 만든 패키지 밖 프로세스가 그것을 보는지 확인한 뒤 지운다. **종료 코드 0(`VIEW: OK`)이 아니면 중단하고 보고한다.**
   셸 자신의 패키지 소속만 보고 안전하다고 판단하지 않는다.
3. 결과(부모 체인, 계정, 세션)를 증거로 남긴다.

## 1-2. QA 자율 범위 (Controller 승인 2026-12-23, Notion 04 §13 · 08-14)

`onall-dev`에서 승인된 후보·시험 항목·합성 데이터 범위 안에서는 QA AI가 파일·명령·클릭별 승인 없이 수행한다.

- **한다:** 후보·도구 해시 대조, 시험 폴더 생성·압축 해제·시험 스크립트 작성과 실행, 합성 입력·설정 화면·UI Automation·클립보드 실기기 시험,
  QA 저장소의 이름 변경 보존과 원복, 후보가 만든 PRIVON Run 항목의 등록·해제, 자신이 시작한 시험 프로세스의 실행·종료, C-gate 확인과 그 범위의
  되돌릴 수 있는 설정 변경·원복, 실패 원인 조사와 필요한 항목 재시험.
- **사람에게 요청한다(한 묶음으로, 꼭 필요할 때만):** 로그아웃·재로그인처럼 AI 세션이 끊기거나 사람이 해야 하는 단계.
- **하지 않고 중단·보고한다:** 본계정·다른 사용자의 데이터·키·인증정보 접근, 실제 개인정보 입력과 외부 전송, 관리자 상승, 앱 설치·제거와 보안 정책 변경,
  출처·소유가 불분명한 저장소의 열람·이름 변경·복원·삭제, 남의 프로세스 강제 종료, 후보 코드 변경, GitHub push·병합·공개. 실제 데이터 위험,
  필수 C-gate 미충족, 화면·계정 경계 불명, 원복 실패도 중단 사유다.
- 최초 FAIL·DIFF·BLOCKED·NOT_RUN은 보존한다. 자동 PASS는 없다.

## 2. 테스트 계층 (무엇을 어디서 실행하는가)

| 계층 | 내용 | 실행 위치 | 필수 여부 |
|---|---|---|---|
| **T0 순수 관리 코드** | Core, Detection, UsSsn, UsMbiSevis, UkProductIntegration·BrProductIntegration·InProductIntegration·CaProductIntegration·AuProductIntegration(가짜 선택·활성화 소스만 사용) 테스트, 확장 프로그램 테스트. 긴 입력 회귀(`EmailLinearTimeTests`, `LongInputDetectionRegressionTests`)와 분류 검사(`tools/check-test-tiers.ps1`)가 여기에 든다. 저장소·네이티브·레지스트리·UI를 쓰지 않음 | 일반 CI + 개발 계정 | CI 필수 검사 |
| **T1 임시 저장소 관리 코드** | 개인 임시 폴더의 `PrivonLocalStore`(DPAPI)나 보이지 않는 WPF 창을 쓰는 테스트(Storage, U.S. product, App 테스트 중 T2 제외분). 사용자 저장소·클립보드는 쓰지 않지만 DPAPI와 사용자 프로필 경로에 닿는다 | **일회용 CI runner(`Windows managed tests`: 제품 입력이 바뀐 PR에서 자동, 수동 실행도 가능) 또는 격리 QA 계정에서만.** 개발 계정에서는 실행하지 않는다 | **CI 필수 검사**(2027-01-01부터, `main` ruleset)(변경 파일이 모두 문서·`extension/`·테스트와 무관한 워크플로임이 확인될 때만 단계를 건너뛰고 성공으로 보고한다. 비교 실패·불확실·알 수 없는 경로·수동 실행이면 실행한다. 그래서 문서 전용 PR이 교착하지 않는다). 후속 보호·stale write·`Verified`·정상 종료 회귀(`LongInputCoordinatorTests`)가 여기에 든다 |
| **T2 네이티브·실제 composition** | 실제 `ClipboardChangeMonitor`·전경 훅·`SessionLockNotificationAdapter`로 composition을 `Start()`하는 클래스. 목록: `.github/windows-native-test-classes.txt` | **QA 계정만** | 출시 검증에 필수 |
| **T3 실기기 QA** | 설치된 PRIVON.exe, 실제 지원 앱(ChatGPT 데스크톱, Claude Desktop, Chrome), 트레이, 잠금, 성능 | **QA 계정만** | 출시 검증에 필수 |

- **개발 계정에서는 T0만 실행한다.** T1은 일회용 CI runner 또는 QA 계정에서만, T2·T3는 QA 계정에서만 실행한다. `ci.yml`의 필수 검사는 T0만 돌리고, T1은 `windows-managed-tests.yml`의 필수 검사가 돌린다.
- **분류 검사:** `tools/check-test-tiers.ps1`은 파일만 읽어(테스트를 실행하지 않음) 새 테스트 프로젝트가 어느 계층에도 없거나 둘에 걸친 경우, T0가 저장소·네이티브 API를 쓰는 경우, 실제 클립보드·전경·세션 잠금 어댑터(인자 없는 생성자)를 만드는 클래스가 `windows-native-test-classes.txt`에 없는 경우, 목록에 낡은 항목이 있거나 회귀 가드가 목록으로 제외된 경우를 CI(`Safe unit tests` 필수 검사 안)에서 실패시킨다. 새 프로젝트는 `ci.yml`(T0), `windows-managed-tests.yml`(T1) 또는 스크립트의 QA 전용 목록 중 한 곳에 넣는다.
  **정적 판별의 한계:** 클래스가 네이티브인지는 인자 없는 실제 어댑터 생성자(`new ClipboardChangeMonitor()` 등)로만 판정한다. 다른 경로로 네이티브 API를 쓰는 새 T1 클래스는 이 검사로 잡지 못하며, 기존 소스 구조 가드와 QA 계정의 T2 실행에 기댄다. 가짜 소스를 주입해 만드는 클래스는 네이티브가 아니다.
- **CI 결과 보존:** T0·T1 실행은 TRX 파일만 Actions 아티팩트(`trx-t0`, `trx-t1`)로 14일 보존한다(실패 포함). 로그·바이너리·사용자 파일·토큰·로컬 QA 증거는 올리지 않는다. 테스트는 합성 데이터만 쓴다.
- 테스트가 실제 사용자 저장소(`%LOCALAPPDATA%\PRIVON`)를 만들거나 바꾸지 않는다. 생산용 생성자로 만든 composition은 만들기만 하고
  `Start()`하지 않는다(소스 구조 가드 테스트가 이를 강제). T2 실행 전후에 `PRIVON*` 폴더 목록이 같은지 확인한다.

## 3. 후보 전달 (본계정 → QA 계정)

본계정에서 한 번 실행한다. 누락·덮어쓰기·해시 불일치·폴더 바꿔치기를 막는다.

```powershell
powershell -ExecutionPolicy Bypass -File tools\qa-stage.ps1 -Version <label> -ZipPath <zip> -SourceArchive <source.zip> -Handoff <지시서.md> -Attach <기대값.txt>,<문장.txt> -BaselineOut <교환 폴더 밖의 경로>
```

- **첨부는 문서만:** `-Handoff`·`-Attach`는 `.md`·`.txt`·`.csv`·`.json`만 받고, 진단 로그·링크·교환 폴더 안의 파일은 거부한다. 대문자 `INPUT:`이 있는 줄이나 `input:`으로 시작하는 줄이 정해진 형태가 아니면 중단한다.
- **지시서와 그것이 쓰는 파일은 함께 반출한다.** 지시서는 [qa-handoff-template.md](qa-handoff-template.md)를 따르고, QA가 읽어야 하는 파일을 `INPUT: <파일 이름>` 줄로 선언한다. 선언한 파일이 반출 목록에 없으면 `qa-stage.ps1`이 폴더를 만들지 않고 중단한다. 지시서와 첨부는 `in\`에 들어가고 BASELINE에 해시가 남는다(따로 손으로 복사하지 않는다. 손으로 넣은 파일은 `qa-verify.ps1`이 거부한다).

- 결과 위치: `C:\Users\Public\PRIVON-QA\<label>\in\`(후보 ZIP, `.sha256`, 소스 archive, `tools\qa-verify.ps1`·`qa-env-check.ps1`·`qa-ui.ps1`·`qa-ui-probe.ps1`, 참고용 `HASHES.txt`)와 `out\`.
- 스크립트는 ZIP과 `.sha256`의 일치, ZIP 안 금지 파일(master.key, PDB, 테스트 바이너리, 진단 로그, `*.bin`)을 반출 전에 검사하고, 복사 후 모든 파일의 해시를 원본과 대조한다. 기존 `<label>` 폴더는 덮어쓰지 않는다.
- **reparse point(junction/symlink) 차단:** 교환 폴더 경로의 어디든 reparse point이면 중단하고, 복사된 트리에 reparse point가 있어도 중단한다.
- **접근 권한:** `in\`은 QA 계정에 읽기 전용(소유자·Administrators·SYSTEM만 전체 권한, 상속 제거), `out\`은 QA 계정에 수정 권한. 결과 ACL을 화면에 출력한다.
- **기준 해시(BASELINE)는 교환 폴더의 `HASHES.txt`가 아니다.** 같은 폴더에 있는 해시는 폴더가 바뀌면 같이 바뀌므로 신뢰하지 않는다. 스크립트가 `-BaselineOut`(교환 폴더 밖)에 쓰는 BASELINE 텍스트를 **다른 경로(채팅·인수인계 메시지)로** QA 세션에 전달한다.
- QA 세션은 (1) `in\tools\qa-verify.ps1`의 `Get-FileHash`를 BASELINE의 해당 줄과 **먼저** 대조하고, (2) BASELINE을 자기 프로필에 파일로 저장한 뒤 `powershell -ExecutionPolicy Bypass -File <in>\tools\qa-verify.ps1 -InDir <in> -Baseline <baseline 파일>`을 실행한다. 모든 파일의 해시 일치, 목록에 없는 파일 없음, reparse point 없음, QA 계정에 쓰기 권한 없음이어야 `VERIFIED`이며, 아니면 그 파일들을 쓰지 않는다. QA가 실행하는 스크립트(`qa-env-check.ps1`)도 같은 방식으로 BASELINE과 대조한 뒤 실행한다.
- 교환 폴더에는 합성 데이터와 보고서만 둔다.

## 4. 세션 시작·종료 점검

QA 계정에서 세션 시작과 종료에 각각 실행한다. 읽기 전용이며 결과를 보고서에 붙인다. 이전 회차에서 **의도적으로 남긴** `PRIVON_BACKUP_*` 폴더는 `-PreservedBackup <정확한 폴더 이름>`으로 알려 주면, `PRIVON` 폴더와 함께 있을 때 "중단된 이전 세션" 경고 대신 확인을 묻는 한 줄이 나온다(목록에는 그대로 나오고, `PRIVON`이 없으면 "원본이 치워져 있다" 안내는 그대로다). 이번 회차에 만든 백업에는 쓰지 않으며, 어떤 폴더인지 확실하지 않으면 쓰지 않는다.

```powershell
powershell -ExecutionPolicy Bypass -File tools\qa-env-check.ps1 -VerifyView
```

```powershell
powershell -ExecutionPolicy Bypass -File tools\qa-env-check.ps1
```

출력: 실행 환경(부모 체인), 계정·OS, 다른 로그온 세션(프로세스 목록의 세션 번호로 판정; 일반 사용자에게 `Win32_LogonSession`은 자기 로그온만 보여 주어 0.4.9 QA에서 동시 로그온을 놓쳤다), C1–C9 관측값, 브라우저·Phone Link·Samsung·클립보드 관리자 프로세스 이름, `PRIVON*` 저장소 폴더 이름·시각·항목 수,
남은 PRIVON/QA 백그라운드 프로세스, **중단된 이전 세션 경고**. 브라우저 프로필·계정 파일·저장소 내용은 열지 않는다.

### C1–C9 판정

| ID | 관측 방법 | PASS 조건 |
|---|---|---|
| C1 클립보드 기록 | 스크립트의 `IsHistoryEnabled()` + 설정 화면 | 끔 |
| C2 클라우드 동기화 | 설정 > 계정이 로컬 계정이거나 동기화 끔 | 끔/불가 |
| C3 Win+V | 스크립트의 `C3 history entries` 줄(기록이 꺼져 있으면 `disabled`, 켜져 있으면 개수만 읽음). 켜져 있으면 합성 문자열 1회 복사 뒤 다시 실행 | `disabled` 또는 0개 |
| C4 Phone Link | 앱의 연결 상태 | 미연결 또는 클립보드 공유 끔 |
| C5 모바일 장치 접근 | 설정 > Bluetooth 및 장치 > 모바일 장치 | 끔 |
| C6 Samsung Multi Control | 앱 UI의 "사용 안 함" | 사용 안 함 |
| C7 Quick Share | 앱 UI | 미구성/클립보드 공유 끔 |
| C8 클립보드 관리자·원격 | 스크립트의 프로세스 목록 | 없음 |
| C9 브라우저 공유 | 스크립트의 프로세스 목록 + 테스트 프로필 사용 | 일상 프로필 미사용 |

프로세스 존재는 ON도 OFF도 증명하지 않는다. 각 앱의 UI 설정값으로 확인한다. 하나라도 OFF 증거가 없으면 실제 클립보드 QA(T2·T3)는 `BLOCKED`.
본계정 세션이 동시에 로그온되어 있으면 위험으로 기록하고, 가능하면 본계정을 로그오프한다.

## 4-1. QA 계정 준비물(최초 1회, Controller가 제공)

| 항목 | 요구 |
|---|---|
| 지원 앱 | ChatGPT Windows Desktop(Microsoft Store 패키지), Claude Desktop(**Anthropic, PBC 서명의 비패키지 설치**와, 0.4.8부터 **MSIX 패키지** 설치), Chrome. 설치 형태별 판정 기준은 [desktop-target-identity.md](desktop-target-identity.md) |
| 계정 | 개인정보가 없는 전용 테스트 계정만. 없으면 해당 경로는 BLOCKED (실제 계정 로그인 금지) |
| Chrome | 일상 프로필 대신 **새 테스트 프로필**: `chrome.exe --user-data-dir=<QA 임시 폴더>`, 로그인 없음, PRIVON 확장은 압축 해제 로드. 프로필 파일은 열지 않는다 |
| 트레이 | 트레이 조작은 아래 §7의 키보드 절차와 §7-1의 메뉴 대상을 쓴다 |
| 로컬 계정 | 클라우드 동기화가 불가능하도록 Microsoft 계정이 아닌 로컬 계정 권장 |

## 5. 기존 PRIVON 저장소 백업·복구

QA 동안 이 계정의 `%LOCALAPPDATA%\PRIVON`을 **삭제하지 않고 이름만 바꿔** 옆으로 치운다. 내용은 열람·복사·분석하지 않는다.

1. `tools\qa-env-check.ps1` 실행, 기존 `PRIVON*` 폴더 이름을 기록(삭제·이동 금지).
2. PRIVON 종료, 자동 시작 항목(`HKCU:\Software\Microsoft\Windows\CurrentVersion\Run`) 값 이름만 기록.
3. 이전 목록 기록: 하위 항목의 상대경로·크기·수정시각(내용·해시 금지) → `before-listing.txt`.
4. `Rename-Item "$env:LOCALAPPDATA\PRIVON" "PRIVON_BACKUP_R<번호>_<yyyyMMdd-HHmmss>"` (이름이 이미 있으면 중단). `PRIVON` 폴더가 없으면 이 단계와 8의 복구는 없고, **이전 회차의 `PRIVON_BACKUP_*`는 그대로 둔다**(이번에 만든 것만 되돌린다).
5. QA 실행(합성 데이터만).
6. PRIVON 정상 종료, 프로세스 없음 확인.
7. QA 상태 보존: 새 `PRIVON`을 `PRIVON_QA_<라벨>_<시각>`으로 이름 변경(삭제 금지).
8. 복구: `PRIVON_BACKUP_*`를 `PRIVON`으로 되돌린 뒤 목록을 다시 만들어 `before-listing.txt`와 **완전히 같은지** 확인. Run 키 값과 바꾼 OS 설정도 원복.

복구가 일치하지 않거나 실패하면 즉시 중단하고 현재 폴더 이름과 목록만 보고한다.

### 중단된 세션 (Interrupted session)

세션이 중간에 끊기면 다음 세션은 먼저 `qa-env-check.ps1`을 실행한다. `PRIVON_BACKUP_*`와 `PRIVON`이 함께 있으면 PRIVON을 실행하지 말고:
(1) PRIVON·QA 백그라운드 프로세스를 `qa-env-check.ps1 -Cleanup`으로 정리, (2) 현재 `PRIVON`이 QA 상태임을 확인하고 `PRIVON_QA_<라벨>_<시각>`으로 이름 변경,
(3) `PRIVON_BACKUP_*`를 `PRIVON`으로 복구, (4) 목록 비교. 어느 쪽이 원본인지 확신할 수 없으면 멈추고 Controller에게 현재 이름·시각·항목 수만 보고한다.

## 6. 프로세스 등록과 세션 종료

- QA가 시작한 PRIVON.exe와 백그라운드 스크립트는 시작 직후 **등록**한다: `tools\qa-env-check.ps1 -Register -ProcessId <pid> -Role <설명>`. 등록 항목은 pid·시작 시각·세션 id·소유자 SID·이름·실행 파일 경로다. 현재 사용자·현재 세션의 프로세스만, 그리고 스크립트 자신과 그 부모 프로세스가 아닌 것만 등록된다. 종류는 **PRIVON과 QA의 스크립트 호스트(powershell·pwsh·cmd)만**이다. 메모장 등 다른 앱은 사용자의 문서를 갖고 있을 수 있어 등록도 정리도 거부한다(직접 닫는다).
- 세션 종료 또는 중단 뒤에는 먼저 `qa-env-check.ps1 -Cleanup`(예행: 무엇을 종료할지만 보여 줌)으로 확인하고, 그 결과가 맞으면 `-Cleanup -Execute`로 실행한다. 예행은 **아무것도 쓰지 않는다**(이미 끝난 프로세스의 기록도 남는다). 이 스크립트는 **관측 모드(기본, 읽기 전용)** 와 **변경 모드(`-Register`, `-Cleanup -Execute`)** 가 분리되어 있다. 실행은 **등록된 프로세스만** 종료한다. 종료 전에 pid·시작 시각·세션·소유자 SID·이름·경로가 모두 기록과 같은지 확인하고, 하나라도 다르면 `REFUSED`로 보고하고 기록을 남긴다(pid 재사용 방지). 프로세스 핸들을 먼저 잡은 뒤 대조하고 그 핸들로 종료하므로, 그 사이 pid가 다른 프로세스에 넘어가도 건드리지 않는다. 시작 시각이나 경로를 읽을 수 없으면 `cannot be read`로 거부한다. 자기 프로세스와 그 부모, 다른 계정의 프로세스는 절대 종료하지 않고, 이름만으로 일괄 종료하지 않으며, **관리자 권한으로 실행하면 거부**한다. 등록하지 않은 PRIVON 프로세스는 목록으로만 보여 주고 종료하지 않는다(트레이에서 종료하거나 등록 후 정리).
- 저장소 폴더는 정리 대상이 아니다(§5 절차로만 다룬다).
- 반복 측정은 길이·간격이 정해진 유한 루프로 쓰고, 무한 루프를 쓰지 않는다.

## 7. UI 조작 안전 (트레이·오클릭 방지)

- 클릭 전에 대상 창 제목과 요소 이름을 확인하고, 다르면 조작하지 않는다(UI Automation `Invoke`/`Toggle`도 같다).
- 트레이 메뉴는 마우스 대신 키보드로 연다: `Win+B` → 방향키로 PRIVON 아이콘 → `Enter`(또는 메뉴 키/`Shift+F10`) → 방향키·`Enter`. 열린 메뉴에는 §7-1의 **메뉴 대상**으로만 키를 보낸다(Windows는 그 동안 보이지 않는 PRIVON 창을 전경에 둔다). 키는 갔는데 메뉴가 반응하지 않으면 제품 관찰로 기록한다(도구 실패가 아니다). 이 절차로 열 수 없으면 사람이 직접 열고 줄 문구를 기록한다. **시작하기 전에 `Esc`를 보내 "초기화"하지 않는다.**
- 지원 앱(ChatGPT 등)에는 입력·붙여넣기·전송을 하지 않는다. 합성 문자열은 클립보드에만 둔다.
- 설정 앱·브라우저는 필요한 화면만 열고 읽은 뒤 닫는다.

### 7-1. 자동 입력은 가드를 거친다 (`tools/qa-ui.ps1`)

QA AI의 터미널이 전경일 때 조작 스크립트가 보낸 `Esc`가 QA AI의 실행을 끊어, 회차가 사람이 알아챌 때까지 멈춘 일이 반복됐다(co5r, ext033co1). 그래서:

- QA 스크립트는 `. in\tools\qa-ui.ps1`을 불러 **그 함수로만** 입력한다. `SendInput`을 직접 부르지 않는다.
  - 키·글자: 창을 `Find-QaWindow`로 하나만 찾아 `New-QaTarget`(제목·프로세스·창 클래스 중 기대값을 반드시 준다)으로 신원(핸들·PID·프로세스 시작 시각·창 클래스·제목)을 잡고 `Send-QaKeys`/`Send-QaText`. 그 창이 전경이 아니면 **아무것도 보내지 않고** `INVALID ATTEMPT`. 보내기 직전에 전경을 한 번 더 대조하지만 그 뒤 1 ms 안쪽의 틈은 남는다. 구두점은 `Send-QaText`로 친다. 전경을 옮기는 조합(`Alt+Tab`, `Win+숫자`, `Ctrl+Esc` 등)은 보내지 않는다.
  - 열린 트레이 메뉴: `Find-QaMenu -ProcessName PRIVON` → `New-QaMenuTarget`. **PRIVON의 WinForms 팝업(제목 없음, 보임)만** 메뉴 대상이 되고, 전경이 **같은 프로세스의 보이지 않는 창**일 때만 추가로 허용한다. 메뉴가 닫혔거나 같은 프로세스의 보이는 창·다른 프로세스가 전경이면 보내지 않는다. 그 밖의 대상은 종전대로 대상 창 자체가 전경이어야 한다. 키가 보내졌다는 것만으로 메뉴가 받았다고 하지 않고 화면의 결과를 읽어 확인한다.
  - `F4`·`Alt+F4`를 보낼 수 있다. `Alt+F4`는 바탕 화면·작업 표시줄·트레이 펼침 창·메뉴·메모장에는 보내지 않는다.
  - 대상 없이 보낼 수 있는 것은 `Win+B`·`Win+D`뿐이다(`Send-QaShellKeys`). 터미널이 전경이면 거부한다(먼저 마우스로 바탕 화면·QA 창을 앞에 둔다).
  - 클릭: `Invoke-QaClick`. 그 좌표의 창이 **대상 창 자체**가 아니면 누르지 않는다(팝업·메뉴·트레이 펼침 창은 그 창을 대상으로 잡는다).
  - 터미널(프로세스 이름·창 클래스·제목), 에이전트, 신원을 알 수 없는 창, 스크립트를 띄운 프로세스의 창은 대상이 될 수 없다. `SendKeys`·`keybd_event`·`SendInput`·UI Automation의 `SetFocus`를 직접 쓰지 않는다.
- 자동 입력을 시작하기 전에 한 번 `in\tools\qa-ui-probe.ps1 -Out out\evidence\ui-probe.txt`를 실행한다. `GUARD: PASS`가 아니면 자동 입력을 하지 않는다(`BLOCKED`).

- **메모장:** 시험 파일은 `New-QaNoteFile`로 만든다(이름에 임의 문자가 붙어 이전 탭과 겹치지 않고, 실행 상태에 적혀 이어 하기 때도 알아본다). 메모장은 **그 파일을 보이고 있을 때만** 키·글자를 받는다. `Send-QaKeys`는 편집 키만 보낸다(방향·`Home`·`End`와 `Ctrl`/`Shift` 조합, `Enter`·`Esc`·`Tab`·`Space`, `Ctrl+A/C/V/X/Z/S`). 메뉴를 열거나 탭을 닫고 바꾸는 키(`Alt`·`F10`·`Ctrl+W`·`Ctrl+Tab`·`Ctrl+숫자`·`Ctrl+N/T/O` 등)는 거부하고, **메모장 안은 클릭하지 않는다**(앞으로 가져올 때는 작업 표시줄 단추). 탭은 `Close-QaNoteTab`으로만 닫는다(저장 확인 뒤. 제목은 키보다 늦게 바뀌므로 `Ctrl+W`를 보내기 전에 그 이름을 버리고, 제목이 바뀔 때까지 기다린다). 창은 닫지 않는다. 이전 회차의 복원 탭은 그대로 두고 저장 여부 대화 상자에 답하지 않는다.
- **줄바꿈·인코딩:** Windows 11 메모장은 `Shift+End`가 줄 끝까지 선택하고 본문을 `\r`로 읽는다. 읽은 글은 `Get-QaLines`·`Remove-QaLineEnd`로 비교한다. 조작 스크립트와 시험 파일은 `Write-QaFile`(UTF-8 BOM)로 쓴다. BOM 없는 비ASCII 스크립트는 `Open-QaRun`이 거부한다(그 함수를 부른 스크립트만 본다. 함께 불러오는 도우미 스크립트는 `Assert-QaScriptEncoding`으로 확인한다).

### 7-2. 중단과 이어 하기

- 회차는 `Open-QaRun`·`Invoke-QaStep`으로 감싼다. 끝난 단계(`done`)는 다시 실행하지 않는다. 실행 중에 세션이 끊긴 단계는 다음 실행 때 `interrupted`로 남고 **새 시도 폴더**에서 다시 한다. 앞 시도가 남긴 것은 지우지 않는다. 단계 결과는 `failed`(판정 불일치, `Assert-Qa`), `invalid`(입력 거부), `absent`(찾는 창이 없음), `error`(스크립트·도구 오류)로 나뉜다. `invalid`·`absent`·`error`는 **원인을 확인해 적기 전에는 제품 결함에서 제외하지 않는다**(제품이 죽었거나 창이 뜨지 않아도 `absent`가 된다). 그 시도에서 이미 보낸 입력 수(`inputs`)도 함께 본다. 넷 다 그대로 두고 다시 하려면 `-Retry`로 분명히 한다. 모든 시도는 `history`와 시도 폴더의 `qa-step-outcome.txt`에 남으며, 보고에는 **최초 결과와 재시험 결과를 함께** 적는다. `Invoke-QaStep`의 반환값이 `done`이 아니면 그에 기대는 단계를 하지 않는다. 한 실행 폴더는 한 번에 한 스크립트만 잡는다(남아 있는 이전 스크립트가 있으면 먼저 끝낸다). 판정은 최초 결과로 한다.
- 이어 하기 전에 `qa-env-check.ps1`로 남은 프로세스·저장소 상태를 확인한다.
- 긴 대기는 조건을 만든 단계에서 `Start-QaWait`, 기다릴 때 `Wait-QaElapsed`(호출 제한보다 길면 `-SliceSeconds`). 처음 시작한 시각부터 세므로 중간에 끊겨도 남은 시간만 기다린다. 나눠 기다리는 `-SliceSeconds`는 `Invoke-QaStep` **밖에서** 부른다(안에서 `$false`가 돌아와도 단계는 끝난 것으로 적힌다). 대기 뒤 단계는 **조건이 유지됐는지**(종료한 PRIVON이 다시 떠 있지 않은지 등) 먼저 확인하고, 아니면 조건부터 다시 만든다(`Start-QaWait`가 새로 센다).
- 중단의 원인을 **도구(입력)**, **자원(메모리 부족 등 에이전트·OS가 작업을 끝냄)**, **사용자**, **제품**으로 나눠 적는다. 앞의 셋은 제품 결과(FAIL)가 아니다. 단계마다 남는 여유 메모리(`run-state.json`)를 함께 본다.

## 8. 성능 측정 (기존 방법 유지 — Controller 수용)

기준(§15 #10): 유휴 CPU 평균 **0.5% 이하**, 안정 상태 메모리 **100 MB 목표**, 지속적 **150 MB 초과 시 원인 조사**, 일반 입력에서 **반복되는 수백 ms 지연이 있으면 실패**, **50K/100K 입력의 탐지 범위 유지**.

- CPU는 논리 프로세서 1개 기준(카운터 원값)과 전체 머신 기준(÷ 논리 프로세서 수)을 **둘 다** 기록하고 판단은 보수적인 앞의 값으로 한다. 메모리는 **Working Set과 Private Bytes를 구분**해 중앙값·최대·지속 구간으로 기록한다. 환경(OS 빌드, CPU, 논리 프로세서 수, RAM, 전원)을 적는다.
- **Working Set이 100 MB 목표를 넘으면 실패로 판정하지 않고 사실대로 기록한다(0.4.1 최종 QA 관측: 중앙값 약 129 MB, 150 MB 미만).** 최적화는 이월한다. 150 MB를 지속적으로 넘으면 원인 조사 대상이다.
- 지연은 클립보드 sequence 변경이 아니라 **내용이 보호 형태로 바뀐 시점**까지를 재며, 연속 복사는 2초까지 폴링해 "끝까지 미보호"가 있는지 본다. 50K/100K는 머리·중간·꼬리 합성값이 모두 보호되는지 확인한다.

## 9. 보고

보고서 하나 + 증거 폴더(`out\`). 판정은 PASS / FAIL / BLOCKED / NOT_RUN만 쓴다. 개인정보가 노출된 사고는 사실만 기록하고 내용을 다시 열람하거나 공유하지 않는다.

- **실기기 사례 한 줄 형식**(`out\evidence\cases-*.txt`, 합성 문장만):
  `<번호> | cfg=<구성> | mail=<ON 또는 OFF> | fg=<전경 창> | in: <복사한 글> | out: <보호 뒤 클립보드> | <MATCH 또는 DIFF 또는 OBS> | <숫자> ms`
  글 안의 줄 바꿈은 `\n`으로 쓴다. 글 안에 ` | `는 쓸 수 없다. 구성 이름은 지시서와 기대값 파일의 것을 그대로 쓴다. 파일은 UTF-8로 저장한다(Windows PowerShell의 `Set-Content`·`Add-Content`는 `-Encoding UTF8`).
  설명은 `#`로 시작하는 줄에 쓴다. 검토 스크립트는 `|`가 있는 그 밖의 줄을 읽지 못하면 문제로 처리하고, QA가 적은 판정은 믿지 않고 다시 계산한다.
- **복사 직전마다 전경 창을 확인한다.** 지원 앱이 아니었던 시도는 `<번호> | cfg=<구성> | mail=<ON 또는 OFF> | fg=<전경 창> | INVALID ATTEMPT | <이유>` 한 줄로 남기고 다시 한다(지우지 않으며 관측으로 세지 않는다). 결정창이 뜨면 누르기 전에 그 사실과 클립보드 상태를 적는다.
- **설정은 좌표 짐작으로 누르지 않는다.** UI Automation으로 이름을 확인한 체크박스만 조작하고 바꾼 뒤의 상태를 적는다.
- **증거 목록:** `out\evidence\MANIFEST-SHA256.txt`(`<sha256>  <상대 경로>`)를 마지막에 만든다. TRX를 포함해 `evidence\`의 모든 파일을 넣는다(숨김 파일이 섞여 있으면 검토가 실패한다).

### 결과 검토 (개발 계정)

```powershell
powershell -ExecutionPolicy Bypass -File tools\qa-review.ps1 -ResultDir <out> -Expected <기대값.txt> -PreserveTo <보존 폴더> [-CandidateZip <QA ZIP> -ReleaseZip <공개할 ZIP>]
```

증거 해시, TRX 합계, 기대값 대비 관측(일치·불일치·**NOT_RUN 목록**), ZIP 항목 차이를 읽기만 해서 보여 주고 결과 폴더는 바꾸지 않는다. 기대값 파일은 `EXP|<구성>|<ON 또는 OFF>|<복사한 글>|<기대 결과 또는 (unchanged)>` 줄로 쓴다. 종료 코드는 0(확인한 범위에서 일치하고 모든 기대값을 관측), 1(문제 있음), 2(문제는 없으나 **미완료**: 관측하지 않은 기대값이나 기대값 없는 사례가 있거나, 사례 줄이 있는데 `-Expected`가 없음)이다. 이 스크립트의 결과는 대조 결과일 뿐 판정이 아니며, 관측하지 않은 항목은 PASS로 세지 않는다.
