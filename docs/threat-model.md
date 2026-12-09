# Threat Model

## OPEN_QUESTION: SEND_INTERCEPTION_CAPABILITY

감사 계약(✅ PRIVON 0.1 최종 감사 · 구현 계약) 3.1의 PHASE0_BLOCKER 조건에 따라 Phase 0에서 실측 검증한 결과, direct typing 경로(키보드로 입력 후 Enter 또는 마우스로 Send 버튼 클릭) 전체를 전역 키보드 후킹·DLL/프로세스 인젝션·네트워크 가로채기 없이 신뢰성 있게 차단하는 방법을 찾지 못했다.

- Enter 단독 전송: `RegisterHotKey` 기반으로 차단 가능함을 확인 (PASS).
- 마우스로 Send 버튼 클릭: transparent overlay 방식을 반복 실측했으나 차단에 계속 실패함 (FAIL).

두 경로 중 하나가 막히지 않으므로, direct typing 전체 경로는 0.1에서 완전 보호 대상으로 주장할 수 없다. 이 OPEN_QUESTION은 닫지 않고 남겨둔다.

## 0.1이 보호하는 것
- Clipboard를 경유하는 전송 경로: 사용자가 원문을 복사하면 PRIVON이 로컬에서 보호본으로 치환하고, 사용자가 직접 붙여넣는다.

## 0.1이 보호하지 않는 것
- Composer에 직접 타이핑된 개인정보가 Enter 또는 마우스 Send 클릭으로 전송되는 경로.
- 이 경로에 대해서는 "보호됨" 표시를 하지 않는다.

## 정정 및 보충 (0.4.0) — 위 기록은 삭제하지 않고 보충한다

위 `SEND_INTERCEPTION_CAPABILITY` 기록은 Phase 0 중간 결과이다. 이후 실측(https://app.notion.com/p/3bcfce3c4fde81bcba35f186a18ddc0f)에서 다음이 추가로 확인되었다. 이 보충은 OPEN_QUESTION을 닫지 않는다.

- **"transparent overlay 차단 실패(FAIL)"의 범위**: 반복 실패한 것은 WPF overlay이다(실제 마우스 Send 차단 4/4 실패, 폐기 후보). 이후 시험한 Native Win32 HWND shield(`WS_POPUP`, layered/topmost/toolwindow/noactivate)는 고정 위치 10/10 차단, 동적 추적 PASS로, **대상이 정상 식별되는 동안에 한해** 조건부로 성공했다.
- **Combined Stress(약 400초)의 실제 전송 누출**: Enter 159/159 차단(실제 전송 0), Shift+Enter 10회 이상 정상. 그러나 Mouse Send는 약 83회 중 81건 차단, **2건 실제 전송 누출**. UIA Send 버튼 탐색은 305회 중 53회 실패, 탐색 공백 3회(3681 / 2456 / 2597 ms, 총 8734 ms, 최장 약 3.7초). 이 공백 동안 스파이크는 shield를 숨겼다(fail-open).
- **직접 쓰기**: `ValuePattern.SetValue()`는 예외 없이 성공처럼 보이나 실제로는 아무것도 바꾸지 않는 no-op이다. `SendInput` 기반 직접 쓰기는 개행/Enter 부작용 때문에 채택하지 않았다.
- **검증 범위의 한계**: 단일 앱(ChatGPT Windows)·단일 환경에서의 실측이며, 클립보드 지연은 1회 표본이다. 위 기록의 검증 상태는 `unverified`이다. 따라서 **direct typing 전체의 fail-closed 보장은 증명되지 않았다**.

### 실험 코드와 출고 제품 코드의 차이

- Enter 핫키(`RegisterHotKey`)와 Native shield는 `tools/UiaInspector`(Phase 0 스파이크)에만 있다. 이 도구는 출고 제품이 아니며, 출고 어셈블리(`src/`)에는 전송을 가로채거나 막는 코드가 없다(키보드/마우스 후킹, 핫키, overlay, `SendInput` 없음).
- 출고 제품의 UI Automation 사용은 `FocusedElement`를 호출 시점에 읽는 **읽기 전용**이다. 컴포저에 쓰지 않는다.
- 스파이크 코드는 결과 보존을 위해 변경하지 않는다.

### 상태 표시의 차이

- **출고 App**: 보호 상태 트래커가 있고(Controller 승인으로 출고 기본 App에 연결), 트레이 툴팁이 마지막 클립보드 처리의 상태(검사 중 / 사용자 결정 대기 / 마지막 처리의 보호본 재작성 확인됨 / 보호 확인 안 됨)를 보여 준다. 실패(Limited, Error)가 2초 이상 이어지면 경고 알림을 한 번 띄운다. 이 표시는 전송을 차단하지 않으며 전송 안전을 보증하지 않는다. 지원하지 않는 앱에서 복사한 내용(또는 텍스트가 아닌 내용)은 검사하지 않으며, 툴팁은 "검사 끝"이 아니라 "지원하지 않는 앱에서 복사됨, 검사 안 함"이라고 표시한다. 아무것도 복사하지 않은 시작 직후에는 "아직 검사한 내용 없음"이라고 표시한다. "검사하지 않음"과 "차단하지 않음"은 서로 다른 사실이다. 사용자가 항목을 원문 그대로 두기로(BypassOnce) 선택하면 툴팁은 "원문 유지를 선택함, 해당 항목은 보호되지 않음"이라고 표시한다. 이는 사용자의 선택(그리고 일회 허용 발급)만을 말하며, 허용이 실제 평가에서 소비되었다는 뜻이 아니다(제품에는 그 평가를 호출하는 곳이 없다). 완료, 보호됨, 검증됨으로 표현하지 않는다.
- **출고 App의 미국 개인정보 탐지(명시적 opt-in, 0.4.0 P1)**: 미국 탐지기 13종의 구현은 `src/Privon.UsProductIntegration`(와 두 코어 `Privon.UsSsn`, `Privon.UsMbiSevis`)에 있고 출고 App이 이를 참조한다. 그러나 **사용자가 Settings에서 직접 켜기 전에는 미국 탐지기가 실행되지 않는다.** 선택 전에는 기존과 똑같은 한국·Global 파이프라인(`DetectionPipeline.CreateDefault()`)만 동작하며 미국 탐지기는 생성조차 되지 않는다. "선택하지 않음"은 인증된 OFF 선택이 아니며, 국가 설정 값으로 바꾸어 표현하지 않는다. 사용자가 켜면 국가 선택(On)과 별도 활성화 기록(`country-activation.bin`, 같은 DPAPI 보호 키·AES-GCM·원자적 교체)이 차례로 기록되고 각각 다시 읽어 확인된다. 활성화 이후의 OFF·손상·인증 실패는 기존 계약(인증된 Off만 팩을 멈추고 나머지는 활성 유지)을 그대로 따른다. 활성화 기록 자체가 손상·인증 실패·더 새로운 버전이면 미국 탐지는 켜지지 않고 "확인할 수 없음"으로 표시하며, 정상적인 OFF 선택으로 표시하지 않는다. 운영 공식 자료(Authority)가 완전히 검증되지 않으면 미국 탐지는 제공·표시되지 않는다. 이 기록들은 같은 Windows 사용자 계정의 무결성·범위를 지킬 뿐, 사람의 의사를 암호학적으로 증명하지 않는다. 트레이의 "준비" 표시는 탐지기를 실행할 수 있다는 뜻이지 보호나 전송 안전이 아니다.
- **실험용 opt-in Host**(`tools/Privon.UsOptInHost`; 출고에 포함되지 않음): 출고 App과 같은 `src/` 탐지기 구현을 쓰되, 별도 활성화 기록 없이 실행 플래그(`--experimental-us-opt-in`)만으로 미국 탐지가 켜지는 실험 구성이다. 출고 패키징은 이름에 `Experiment` 또는 `OptInHost`가 들어간 산출물을 거부한다.

### Clipboard `Verified`의 의미

`Verified`는 PRIVON이 클립보드 텍스트를 재작성하고 다시 읽어 확인했다는 뜻이다. 붙여넣기나 전송이 차단되었다는 뜻도, 안전하다는 뜻도 아니다. 이 제품은 붙여넣기와 전송을 차단하지 못한다.

### 후속

전송 통제가 가능한지는 [Send Guard Proof Contract](send-guard-proof-contract.md)의 합격 조건(G1~G4)과 [측정 프로토콜](send-guard-measurement-protocol.md)로 별도로 검증한다. 그 결과가 나오기 전까지 이 문서의 "0.1이 보호하지 않는 것"은 그대로 유효하다.

## 정정 및 보충 (0.4.1) — 위 기록은 삭제하지 않고 보충한다

이 보충은 LOG-446에서 승인한 0.4.1-beta 버전별 적용 범위를 반영하며 역사적 계약을 소급 변경하거나 `SEND_INTERCEPTION_CAPABILITY` OPEN_QUESTION을 닫지 않는다. v0.4.1-beta는 공개 게시되지 않았고 릴리스 검증은 보류 중이다.

### O-3: Level 3 자동 보호와 잔여 노출

- 지원되는 대상이 전경일 때 clipboard에서 Level 3 값이 감지되면, PRIVON은 결정을 기다리지 않고 같은 복사의 모든 보호 대상 값을 한 번의 guarded write로 쓰고 read-back으로 확인한다(041-JP-TRIGGER-23). 쓰기는 읽은 시점의 clipboard sequence와 일치하고 전경 대상이 같을 때만 수행한다. 읽은 이후 새 복사가 있으면 덮어쓰지 않는다.
- 쓰기가 실패하면 보호되었다고 표시하지 않는다. 마지막 재시도까지 재시도 가능한 실패가 이어지고 clipboard가 바뀌지 않았으며 같은 복사임이 다시 증명될 때에 한해 결정창을 대체로 띄운다. 이때 원문은 clipboard에 남는다.
- O-3은 OPEN이다. 쓰기 전·중의 구간, 쓰기 실패 후 원문 잔존, 지원하지 않는 대상, 종료·잠금, Windows clipboard 기록·클라우드·동기화·휴대폰 연동·서드파티 관리자에 남은 원문은 해결되지 않았다.

### 전경 전환(ALIGN)과 대상 인증

- 전경 알림(hook)은 재캡처를 시도할지 정하는 힌트일 뿐 인증이 아니다. 인증은 항상 새로 캡처한 identity와 기존 대상 게이트로 하고, 쓰기 직전에도 대상 일치를 다시 확인한다.
- 대상 PID가 재사용될 가능성(A2)은 OPEN으로 남아 있다.
- Web 대상은 인증된 확장 연결, 활성 origin, 세션, revision, 전경 epoch를 모두 확인하며 하나라도 맞지 않으면 승인하지 않는다. 지원 origin은 `https://chatgpt.com`, `https://claude.ai`, `https://gemini.google.com`, `https://grok.com`, `https://chat.deepseek.com`뿐이다. Web 경로에서는 composer 읽기를 하지 않는다(`WEB_COMPOSER_READ_EXCLUDED`). 이것이 §15의 면제는 아니다.

### `Verified`와 composer 확인의 구분

- 앞의 "Clipboard `Verified`의 의미"는 그대로 유효하다. LOG-446에 따라 0.4.1-beta의 `Verified`는 clipboard 재작성과 read-back이 확인되었다는 뜻이며 composer 수준 확인이나 자동 전송 차단이 아니다. 사용자가 직접 붙여넣고 전송한다. 정책상 필수 보호 및 지원 대상 확인은 검증 의무로 유지한다. 원본 §9의 composer 기술적 간극은 OPEN이다.
- composer 텍스트를 읽어 비교하는 내부 기능(`ClipboardComposerVerifier`)이 있다. 소스상 Windows 경로에서만, 검증된 clipboard 재작성 뒤 coordinator와 decision resolver가 각각 조건부로 비교 대상을 등록(Publish)한다. 등록은 거부될 수 있고(예: 이미 오래된 상태), 거부되어도 clipboard 성공 상태는 그대로이며, 등록 결과는 상태 표시에 반영되지 않는다. Web 경로는 등록하지 않는다. 이 등록은 composer 검증이 아니다. 제공된 production 소스 범위에서 `VerifyAsync` 호출은 찾지 못했으나(문자열 검색), 저장소 전체 호출 그래프는 확인하지 않았다.

### 활성화, 저장소, 진단

- 활성화 기록을 검증할 수 없으면 해당 pack은 꺼진 채로 유지된다. 후보 소스에서는 일본의 저장된 설정 상태가 트레이 메뉴 줄로도 표시된다(저장 상태만 보여 주며 탐지기 가동이나 보호를 뜻하지 않는다. 구현 후보이며 테스트·QA로 검증되지 않았다). 그 줄이 없는 빌드에서는 사용자가 켜 둔 보호가 검증 불가 때문에 꺼져 있어도 Settings를 열기 전에는 알 수 없다. 활성화·선택 기록은 국가별 항목으로 공유 파일에 저장되며, 없거나 손상된 파일 위에 저장하면 파일이 통째로 교체되어 다른 국가 항목이 사라질 수 있다. 자동 복구는 없다.
- 신뢰/예외 저장소 손상은 비어 있는 안전 기본값으로 처리되고 알 수 없는 항목은 신뢰되지 않는다. 기존 마스터 키가 있으나 사용할 수 없을 때 그 키를 덮어쓰지 않는다.
- 진단 로그는 환경 변수 `PRIVON_ENABLE_DIAGNOSTICS=1`일 때만 만들어지며, 이벤트에는 열거형·숫자·불리언과 프로세스 이름·번호만 담긴다(원문 텍스트 필드 없음). 파일은 `%TEMP%`에 만들어지고 다른 로컬 프로세스가 읽을 수 있으며 보존 정책은 없다.
