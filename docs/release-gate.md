# Release Gate

## Phase 0 결과에 따른 범위 조정

Phase 0 기술 스파이크 결과에 따라, 0.1의 Release Gate는 **Clipboard-first protection 경로**를 기준으로 적용한다. Direct typing(키보드+마우스 Send) 전체 경로에 대한 "보호 성공" 게이트는 0.1에 적용하지 않는다 — 이 경로는 애초에 보호됨으로 출시되지 않기 때문이다 (threat-model.md의 OPEN_QUESTION: SEND_INTERCEPTION_CAPABILITY 참고).

기존 감사 계약(✅ PRIVON 0.1 최종 감사 · 구현 계약) 15장의 Release Gate 조건들은 그대로 유효하며, 이 문서는 그 중 clipboard 경로에 해당하지 않는 항목의 적용 범위만 명확히 한다.

## 0.1 Release Gate 대상
- Clipboard 감지 → 치환 → read-back 검증 → 사용자 붙여넣기까지의 전체 흐름
- Clipboard 경로 기준의 Level 1~3 탐지 정확도
- 로그/telemetry에 clipboard 원문 미노출
- ChatGPT가 아닌 다른 앱 사용 중 clipboard 처리가 잘못 개입하지 않는지

## 0.1 Release Gate 비대상 (명시적 제외)
- Direct typing 후 Enter 또는 마우스 Send로 전송되는 경로의 "보호 성공" 검증 — 이 경로는 보호 대상이 아니므로 게이트가 성립하지 않는다.

---

# 0.4.0-beta Release Gate 적용 범위

> 이 섹션은 위의 0.1 내용과 독립적으로 추가된 0.4.0-beta 전용 섹션이다. 위의 0.1 Release Gate 내용과 기존 감사 계약 15장(§15)의 원본 조건은 변경하지 않는다.
> 이 섹션은 Controller가 승인한 제품 범위를 기록하는 문서 정리이다. **Release Gate PASS 선언, §15 조건의 면제, 릴리스 완료, 공개 배포 승인이 아니다.**

## 0.4.0-beta 확정된 제품 범위 (Controller 승인)

- 대상 플랫폼: Windows 11 x64
- Clipboard-first 개인정보 탐지, 그리고 지원된 경로에서의 치환 및 read-back 검증
- 미국 개인정보 탐지 13종
- 미국 기능은 P1 명시적 Opt-in 방식이며 기본값은 OFF
- 기존 한국 및 Global 보호는 유지

## 0.4.0-beta 비보장 기능

다음 항목은 0.4.0-beta의 제품 기능 범위에서 제외된다. 제품이 이를 보장하거나 제공한다고 주장하지 않는다.

- 직접 타이핑한 내용의 전송 차단
- Enter 키 및 마우스 Send 클릭 차단
- 실제 사용자 전송 이벤트 감지 보장
- 실험용 SendGuard X0
- 자동 업데이트
- 후속 국가 및 플랫폼 확장

이 항목들을 제품 범위에서 제외하는 것은 기능 범위의 결정일 뿐이다. 이와 관련된 미해결 기술 문제가 해결되었다는 선언이 아니며, 아래 "후속 개발 대상"의 OPEN 항목은 그대로 유지된다.

## 기존 §15 Release Gate의 적용 구분

0.4.0-beta에서 기존 §15 조건을 어떻게 다루는지 구분하여 기록한다. 이 구분은 적용 범위의 정리이며, 어떤 §15 조건도 이 문서에 의해 면제되거나 PASS 처리되지 않는다.

### #1 Send interception

- 0.4.0은 Clipboard-first 범위로 확정되었다. 따라서 직접 전송 차단의 성공을 제품 기능이라고 주장하지 않는다.
- 그러나 기존 §15 #1의 Phase 0 blocker는 **현재 OPEN** 상태이다.
- 기능 범위의 결정만으로 기존 출시 조건이 정식으로 면제되었다고 선언하지 않는다. 0.4.0에 대한 이 조건의 공식 적용 여부와 이를 판단하는 승인 권한은 별도로 확인해야 한다.

### #8~#9 Update / Rollback

- 자동 Updater는 이번 버전의 출고 기능이 아니다.
- 자동 업데이트 경로에 관한 조건을 적용 제외로 볼 수 있는지는 공식 판단이 필요하다. 이 문서는 그 판단을 대신하지 않는다.
- 수동 설치 및 업그레이드, 기존 저장소와 설정의 호환성, 복구 안전성은 검증되었다고 주장하지 않는다.

### #2~#7, #10~#12

- 제품에 실제로 적용되는 범위에서 그대로 유지한다.
- 기존 테스트 증거는 활용하되, 부족한 증거나 승인이 필요한 항목을 임의로 PASS 처리하지 않는다.

## 후속 개발 대상 (모두 OPEN)

| 항목 | 내용 | 상태 |
|---|---|---|
| A-1 | 전송 차단 | OPEN |
| O-3 | 원문 클립보드 잔존 | OPEN |
| Narrator | 접근성 제한 | OPEN |
| A2 | PID 재사용 | OPEN |
| R-1 | 활성화 확인 실패 시 미국 보호 중단 | OPEN |

O-3에 대한 0.4.1의 완화(041-JP-TRIGGER-23, Controller 승인): 지원되는 대상에서 Level 3 값이 감지되면 결정을 기다리지 않고 같은 복사에서 정책상 보호하거나 확인을 요청해야 하는 모든 값을 한 번의 가드된 쓰기로 보호한다. 이것은 "결정 대기 중 원문 잔존" 구간만 줄이는 완화이며 O-3을 해결했다는 선언이 아니다. 상태는 OPEN 그대로이다. 쓰기 실패 후 결정창 대체(원문 잔존), 비지원 대상, 쓰기 전 종료·잠금, 복사 직후 쓰기 완료까지의 구간, Windows 클립보드 기록·클라우드·서드파티 관리자에 남은 원문은 해결되지 않았다. 어떤 §15 조건도 이 항목으로 PASS 처리되지 않는다.

Controller 결정에 따라 위 항목들을 단계적으로 개선하고, 1.0 정식 출시 이전에 해결하고 검증하는 것을 목표로 한다. 이 목표는 0.4.0-beta 공개 출시에 대한 위험을 자동으로 수용한다는 의미가 아니다.

## 여전히 공식 결정이 필요한 항목

- §15 #1(Send interception, Phase 0 blocker OPEN)을 0.4.0에 어떻게 적용할 것인지, 그리고 이를 결정하는 승인 권한
- §15 #8~#9(Update / Rollback) 중 자동 업데이트 경로 조건의 적용 제외 여부
- 수동 설치 및 업그레이드, 기존 저장소·설정 호환성, 복구 안전성에 대한 검증 증거와 판단
- 후속 개발 대상 OPEN 항목(A-1, O-3, Narrator, A2, R-1)을 0.4.0-beta 공개 출시 전에 어떻게 다룰 것인지

---

# 0.4.1-beta Release Gate 적용 범위

> 이 섹션은 위의 0.1 및 0.4.0-beta 내용과 독립적으로 추가된 0.4.1-beta 전용 섹션이다. 위의 내용과 기존 감사 계약 15장(§15)의 원본 조건은 변경하지 않는다.
> 이 섹션은 Controller가 LOG-446에서 승인한 0.4.1-beta 버전별 적용 계약과 소스 관측 사실을 기록한다. 역사적 계약은 소급 변경하지 않는다. **Release Gate PASS 선언, 미검증 조건의 면제, 릴리스 완료 또는 공개 배포 승인이 아니다.** v0.4.1-beta는 공개 게시되지 않았다.

## 0.4.1-beta 제품 방향 (Controller 승인)

- 릴리스 태그는 `v0.4.1-beta`, 발행 인자는 `-Version 0.4.1-beta`이다.
- 일본 개인정보 clipboard-first 보호를 추가한다. 일본 탐지는 명시적 opt-in이며 기본값은 OFF이다([japan-pack.md](japan-pack.md)).
- 기존 지원 보호는 유지한다: 한국 및 Global 보호, 미국 개인정보 탐지(opt-in), ChatGPT·Claude 데스크톱, Chrome 웹 origin.
- 신규 기능 확장은 없다. 검증 도구 개발은 동결되어 있다.

## 0.4.1-beta에 통합된 변경

- ALIGN: 전경 전환 신호와 race 보정. 전경 알림은 재캡처를 시도할지 정하는 힌트일 뿐이며, 인증은 항상 새 캡처와 기존 대상 게이트로 한다.
- D1: 일본어 상세 주소(건물 접미 포함) 탐지. 건물명이 인식 규칙에 맞지 않으면 보호 범위에서 빠질 수 있다(japan-pack.md의 DEFERRED 참고).
- O-3: Level 3 자동 보호 정책(아래).
- 일본 저장 상태 표시(구현 후보): 트레이 메뉴의 "Japan Detection" 줄과 저장 실패 후 표시 갱신. 저장된 설정 상태만 보여 주며, 탐지기 가동이나 보호를 뜻하지 않는다. 테스트·QA로 검증되지 않았다.
- A+: 격리된 가짜(fake) 통합 테스트가 로컬에 통합되어 있다. 이것은 실기기 검증을 대신하지 않는다.

## 지원 대상 권한 (정정 기록)

- 원본 0.3 계약과 v0.3.0 ChatGPT + Claude Windows는 FINAL/FROZEN이다.
- 0.3.1의 정확한 지원 origin은 `https://chatgpt.com`, `https://claude.ai`, `https://gemini.google.com`, `https://grok.com`, `https://chat.deepseek.com` 다섯 곳이다. 인증된 브라우저 식별, 활성 origin, 세션, revision, 전경 epoch 요구는 그대로 유지한다. 새로운 브라우저나 origin 확장은 없다.
- `WEB_COMPOSER_READ_EXCLUDED`는 Web 인증에만 적용되며 §15 전체에 대한 면제가 아니다.

## 0.4.1-beta 비보장 기능

0.4.0-beta의 비보장 목록은 그대로 유효하며, 다음을 다시 명시한다. 제품이 이를 보장하거나 제공한다고 주장하지 않는다.

- 직접 타이핑한 내용의 전송 차단, Enter 키 및 마우스 Send 클릭 차단 (A-1 미구현)
- composer까지 확인한 "검증됨" 상태
- 자동 업데이트, 코드서명, 서명된 manifest, 자동 rollback
- Edge, Antigravity

## "Verified"의 의미 (clipboard와 composer의 구분)

- 제품에서 `Verified`(트레이 문구 "Last rewrite to protected form verified")는 PRIVON이 보호본을 clipboard에 쓰고 다시 읽어 확인했다는 뜻이다. composer에 붙여넣어진 내용을 읽어 확인했다는 뜻이 아니다.
- 원본 감사 계약 §9의 composer read-back 및 final validation 기준은 역사적으로 유지한다. LOG-446에서 승인한 0.4.1-beta 범위에서는 Verified를 clipboard write/read-back으로 한정한다. 실제 composer 검증이나 전송 차단을 보장하지 않으며 그 기술적 간극은 OPEN이다. 지원 대상 확인 및 정책상 필수 보호 검증은 유지한다.
- 검토한 소스 범위에서 `ClipboardComposerVerifier`의 검증 결과가 보호 상태 표시에 반영되는 경로는 관측되지 않았다(저장소 전체 호출처 검색은 하지 않았다).

## O-3 Level 3 자동 보호 정책 (041-JP-TRIGGER-23, Controller 승인)

- 지원되는 대상이 전경일 때 승인된 clipboard 입력에서 Level 3 값이 감지되면, 결정을 기다리지 않고 같은 복사에서 정책상 보호하거나 확인을 요청할 모든 값(Level 3·2·1)을 한 번의 guarded write와 read-back으로 보호한다. Level 1만 있는 경우의 결정 흐름은 그대로이다.
- 보호가 필요한 값이 canonical 값을 갖지 못하면 쓰기 없이 처리 실패로 종료하며, 보호되었다고 표시하지 않는다.
- 쓰기가 실패하면 Verified로 표시하지 않는다. 재시도 가능하고 clipboard를 바꾸지 않은 실패가 마지막 재시도까지 이어지고 같은 복사가 그대로임이 다시 증명될 때에 한해 결정창을 대체 수단으로 띄우며, 이때 원문은 clipboard에 남는다. 그 밖의 실패는 결정창 없이 제한/오류로 표시한다.
- O-3은 해결되지 않았다. 원문이 Windows clipboard 기록, 클라우드·동기화, 서드파티 관리자 등 PRIVON의 통제 밖에 남는 문제와 위 대체 경로의 원문 잔존은 OPEN이다.

## 활성화와 저장소 안전

- 미국과 일본의 활성화 기록은 같은 인증된 파일(`country-activation.bin`)에 국가별 항목으로 저장되고, 켜기/끄기 선택은 다른 파일(`country-settings.bin`)에 같은 방식으로 저장된다(소스 `PrivonLocalStore` 기준). 활성화 기록을 검증할 수 없으면 해당 pack은 꺼진 채로 유지되며, 이는 사용자의 선택이 아닌 검증 불가 상태로 표시한다. 이 기록은 한국·Global 탐지기를 켜거나 끄지 않는다. 활성화 파일이 손상되면 그 파일을 쓰는 두 pack의 활성화가 모두 검증 불가가 된다.
- 저장 시 파일이 없거나 손상·인증 실패이거나 이미 본 개정보다 오래된 경우 그 파일은 통째로 교체되어 같은 파일의 다른 국가 항목이 사라질 수 있다. 활성화 파일이 교체되면 다른 pack은 "활성화 기록 없음"(NotSelected)이 되고, 선택 파일이 교체되면 다른 pack의 저장된 선택(꺼짐 포함)이 사라져 기본(켜짐) 규칙이 적용된다. 파일이 온전하면 다른 국가 항목은 유지되고 기록 하나만 나쁜 경우에도 다른 항목은 버려지지 않는다. 자동 복구나 재활성화는 없으며, 두 파일 사이의 원자성은 주장하지 않는다.
- 후보 소스에는 트레이 메뉴의 "Japan Detection" 줄(저장된 설정 상태만 표시)과 저장 실패 후 표시 갱신이 포함되어 있다. 이는 구현 후보이며 테스트·QA로 검증되지 않았고 공개 릴리스에 포함되었다는 뜻이 아니다. 사용자가 켜 둔 보호가 조용히 꺼질 수 있는지에 대한 최종 판단은 이 후보의 검증 이후 Controller 결정 대기 항목이다.
- 활성화 이후 선택 기록이 손상되거나 인증에 실패하면 활성화된 pack은 기본(켜짐) 규칙으로 계속 실행된다(보호 쪽 fallback). 이 경우는 사용자가 확인한 선택이 아니며, 저장된 "꺼짐"이 사라지는 것이 유익하다고 주장하지 않는다.
- 신뢰/예외 저장소가 손상되면 비어 있는 안전 기본값으로 처리하며, 알 수 없는 값을 신뢰된 것으로 취급하지 않는다. 기존 마스터 키가 있으나 사용할 수 없으면 저장된 설정 대신 보호 기본값으로 실행하며 그 키를 덮어쓰지 않는다.
- 위 동작은 소스 검토로 관측한 것이며 실행으로 검증되지 않았다.

## 기존 §15 조건의 0.4.1-beta 상태 기록

이 표는 상태 기록이다. 어떤 항목도 PASS 또는 N/A로 처리되지 않는다. 현재 공식 Gate는 INCOMPLETE이다.

| §15 | 0.4.1-beta 상태 기록 |
|---|---|
| #1 Send interception | 0.4.1-beta는 수동 붙여넣기·전송의 clipboard-first 경로만 지원하며 자동 전송 차단을 보장하지 않는다(LOG-446). **적용 범위:** 지원 대상(ChatGPT Windows Desktop, 비패키지·Anthropic, PBC 서명의 Claude Desktop, 지원되는 Chrome 웹 경로)에서 복사된 텍스트를 보호본으로 바꿔 쓰고 다시 읽어 확인하는 데까지다. 지원 대상 판정과 비지원 앱 비개입은 코드·테스트와 격리 QA(ChatGPT 양성 경로, 비지원 앱 `Copied from unsupported app, not scanned`, 이 PC의 MSIX Claude는 설계상 미지원 확인)로 관측되었다. **미검증:** 실제 브라우저의 Chrome 웹 경로, 비패키지 Claude 설치의 양성 경로. 두 항목은 PASS가 아니며 Known Issues에 명시한다. A-1 및 Phase 0 기술적 간극은 OPEN이다. |
| #2 Level 3 leak | Level 3 값을 포함한 복사는 즉시 자동 보호하고 결정창은 폴백이다(O-3). 근거: `O3AutoProtectCoordinatorTests`, `O3CanonicalFailClosedTests`, `AplusIsolatedIntegrationTests`(실제 coordinator·monitor, 합성 입력), 격리 QA의 연속 복사 1,000쌍 전부 2초 이내 보호(직전 QA 라운드)와 closeout QA 진단 로그의 쓰기 37건 전부 시작·완료 대응. **잔여 위험(OPEN):** 다른 프로그램이 클립보드를 약 0.9초 이상 점유하면 재읽기 4회×250ms를 소진해 원문이 남고 결정창이 뜨지 않는다(5/5 관측, 트레이는 "not fully confirmed" 표시). 재시도 확장은 0.4.2 이후로 이월(CD-6)하며 공개한다. 단일한 '지원 corpus' 목록 문서는 없고 기준은 탐지기별 테스트 fixture이다. 그 범위를 넘는 재현율은 주장하지 않는다. |
| #3 확정형 Level 2 누락 | Level 2(전화·이메일 등)는 확인 없이 자동 보호한다. 근거: 탐지기 테스트(Detection 1,076, Jp 통합 478, UsSsn 350, UsMbiSevis 242, U.S. 통합 1,145)와 App 실행 경로 테스트, 격리 QA의 실제 보호 관측(합성 한국어 전화·주민번호, 일본어 이름). fixture 밖 입력의 누락은 보장하지 않는다(README '보장하지 않는 것'). '지원 corpus'를 탐지기별 fixture로 본다는 범위 정의를 Controller가 승인하기 전에는 PASS가 아니다. |
| #4 composer read-back 불일치 | LOG-446에 따라 제품의 검증 범위는 clipboard write/read-back이다. composer 검증은 보장하지 않으며 기술적 간극은 OPEN이다. 지원 경로의 clipboard 검증 증거는 미완료이다. |
| #5 final validation 후 잔존 | 성공적으로 보호된 clipboard 출력에는 정책상 보호가 필요한 개인정보가 남아서는 안 된다. 명시적 1회 원문 허용·확인 대기·실패를 보호 완료와 구분하며, 검증되지 않은 결과를 Verified로 표시하지 않는다. 실행 검증은 미완료이다. |
| #6 stale revision 적용 | generation과 clipboard sequence 비교로 거부하는 구현이 관측되었다. 실행 검증은 완료되지 않았다. |
| #7 로그/telemetry 원문 | 진단은 기본 꺼짐이며 이벤트 필드는 메타데이터뿐이다. 진단 ON 격리 QA 두 라운드의 로그(약 157줄, 1,546줄)에서 합성 원문 검색 0건. 진단을 켜지 않은 경로와 장시간 사용의 원문 부재는 증명하지 않았다. |
| #8, #9 Update/Rollback | 이 릴리스 계열에는 자동 updater가 없다(README). 94de337 빌드 런타임 관측: 유휴 시작·10분·30분과 부하 시험 뒤 TCP 0, UDP 0. 수동 릴리스의 무결성은 ZIP SHA-256·ProductVersion 정확 일치로 확인한다. 설치·0.4.0→후보 업그레이드(설정·예외 보존)는 94de337 빌드에서 PASS, 다운그레이드는 범위 밖(NOT_RUN). |
| #10 성능 | 기준(유휴 CPU 평균 0.5% 이하 목표, 안정 메모리 100MB 이하 목표, 지속 150MB 초과 시 조사, 짧은 일반 입력에서 수백 ms 지연 반복은 실패, 50k/100k 문자 coverage 유지)은 그대로이며 #10은 필수 조건이다. **실측 기준 빌드는 `94de337`**(round2 QA, ProductVersion `0.4.1-beta-qa.round2+94de337…`)이다. 최종 후보와의 제품 소스 차이는 `src/Privon.App/SettingsWindow.cs` 한 파일(설정 창 표시 문구, +12/−4줄)이며 최종 후보 빌드에서는 다시 측정하지 않았다. 결과: 유휴 CPU 평균 0.019%(논리 프로세서 1개 기준, 1,297샘플), Working Set 중앙값 129.45MB·최대 132.35MB(100MB 목표 초과, 150MB 초과 샘플 0), Private Bytes 최대 53.0MB, 부하 중 Working Set 최대 110.5MB, 일반 입력 1,200회 전부 보호·중앙값 15–16ms·200ms 이상 1회, 50k/100k 문자 전부 탐지·보호(처리 63–117ms). Working Set의 목표 초과는 기록하고 최적화는 이월한다(CD-5). |
| #11 잠금/새 composer/종료 후 상태 | 세션 잠금 시 코드는 결정 scope·grant와 대기 중인 composer 확인 참조만 무효화한다(보호 상태 표시 문구는 건드리지 않는다). 격리 QA(2026-12-10)에서 열려 있던 결정창이 잠금으로 사라지고 클립보드가 그대로임을 관측했다. 잠금 직후와 새 대화 시작 후에도 트레이는 마지막 보호 결과 문구를 유지했다. 이 문구가 오래된 상태를 암시하는지는 열린 결정 사항이다. 종료 후 상태는 정상 종료와 저장소 불변만 관측되었다. |
| #12 손상된 저장소 | 94de337 빌드의 격리 QA에서 설정·국가·예외 파일 손상 시 안전 기본값 처리와 강제 종료 후 재실행의 저장소·설정 정상을 관측했다(PASS). 최종 후보 빌드에서 다시 실행하지 않았다. |

## 릴리스 검증 현황 (보류)

- 전체 자동 테스트와 격리 실기기 검증은 아래 closeout 기록과 같이 부분적으로만 수행되었다(W1b는 BLOCKED). 릴리스 패키지 provenance 확인은 최종 ZIP에서 다시 수행해야 한다. 과거에 보고된 테스트 수는 현재 사실이 아니다.
- 실기기 QA는 C1~C9 공유 안전 요건의 현재 양성 증거가 확립되기 전에는 수행하지 않는다.

## 0.4.1 closeout 검증 기록 (후보 commit 3d135a6, 2026-12-10)

이 기록은 실제 관측만 적는다. 공식 Gate는 여전히 INCOMPLETE이며 이 기록으로 PASS가 되는 항목은 없다.

- **CI(일회용 runner):** 안전 단위 테스트 1,704개, 수동 관리 테스트(Storage 129, U.S. 통합 1,145, App 2,464) 통과. 이는 보안 계약 PASS가 아니다.
- **격리 QA 계정:** Storage 129, U.S. 통합 1,145, Jp 통합 478, App 2,957(네이티브·실제 composition 포함), Windows 통합 567(1개 건너뜀: W1b), 실패 0. `Privon.E2E.Tests`는 실행 가능한 프로젝트가 없다.
- **Protect All 이상(P0 후보):** 기준 시나리오와 busy 선행 시나리오 15회에서 재현되지 않았다. 진단 로그의 PRIVON 클립보드 쓰기 37건은 모두 시작·완료가 대응했다. QA 환경의 Claude 호스트가 클릭 시 클립보드를 쓰는 것이 관측되어(소유자 `claude`, PRIVON 쓰기 이벤트 없음) 이전 이상 2건이 같은 원인일 가능성이 있으나 증명되지 않았다. 코드상 PRIVON의 쓰기 경로는 방금 읽은 텍스트의 보호본만 쓴다. 상태: PRIVON 결함 증거 없음, 이전 관측의 원인은 UNKNOWN. 호스트 비개입 확인이 없으므로 Controller 결정(2026-12-10)에 따라 OPEN으로 이월한다.
- **O-3 잔여:** 클립보드를 1.2초 점유하면 5/5에서 원문이 남고 결정창이 뜨지 않았다(문서화된 계약 동작). OPEN.
- **실행하지 못한 것:** 결정창과 겹친 앱 상황(테스트 계정 필요), Chrome 웹 경로(전용 테스트 프로필 필요), Claude 비패키지 설치의 양성 경로, `status cannot be determined`. BLOCKED 또는 NOT_RUN이며 PASS가 아니다.
- **성능·설치·복구:** 실측 기준은 `94de337` 빌드(round2 QA)이다. 최종 후보(3d135a6)와의 제품 소스 차이는 `SettingsWindow.cs` 한 파일뿐이며 이 세 항목은 최종 후보에서 다시 측정하지 않았다(위 #10, #8/#9, #12 행).
- **빌드 경고:** 솔루션 빌드는 경고 15개·오류 0이며 전부 테스트 프로젝트의 분석기 경고(xUnit 분석기 14개와 테스트 코드의 nullable 주석 경고 1개)이다. 배포 제품 프로젝트의 경고는 0이다. 출시 기준은 "배포 제품 프로젝트 경고 0·오류 0"이며(Controller 승인 2026-12-10), 비차단 테스트 경고 15개는 기록하고 0.5 이전에 정리한다.
- **배포 고지(Microsoft 구성요소):** Microsoft의 "License information for .NET on Windows"를 적용했다. 단일 파일 PRIVON.exe에 내장된 .NET 런타임과 `PresentationNative_cor3.dll`·`vcruntime140_cor3.dll`·`wpfgfx_cor3.dll`은 **.NET Library License**, `D3DCompiler_47_cor3.dll`은 **Windows SDK License**, 그 밖의 관리형 라이브러리와 `PenImc_cor3.dll`은 MIT이다(이전에 전부 MIT로 적은 것은 틀렸다). 5개 DLL은 .NET 10.0.11 런타임 팩과 바이트 일치하며 유효한 Microsoft 서명이 있다. 두 Microsoft 라이선스의 재배포 조건과 현재 상태: (1) 응용 프로그램의 일부로만 배포 — 충족, (2) 상표 사용 금지 — 충족, (3) 소스 공개를 강제하는 Excluded License 아님 — PolyForm Shield는 해당하지 않음, (4) 저작권 표시 — LICENSE의 `Required Notice:` 줄, (5) 최종 사용자에게 Microsoft 조항을 최소한 같은 수준으로 보호하는 약관 동의를 요구 — ZIP의 `licenses\MICROSOFT-COMPONENTS.txt`가 해당 조항과 사용 시 준수를 명시하고 공식 라이선스 전문을 동봉(법적 충분성은 이 프로젝트가 판단하지 않음), (6) **Microsoft에 대한 면책(indemnify) 의무 — 문서로 해소할 수 없고 배포 자체로 발생하는 위험이며 Controller 수용 사항**, (7) 데이터 수집: 단일 파일 런타임은 Windows 오류 보고(WER) 충돌 보고서에 추가 텔레메트리를 넣으므로 README와 고지에 공개했다. 패키징 스크립트는 LICENSE·고지 6개 파일을 ZIP에 넣고 DLL 해시가 다르면 중단한다.
- **W1b:** 진단 이벤트가 같은 순간의 hook 창 소유자와 전경 창을 함께 보여 주지 못하는 **진단 관측성 한계**(기본 꺼짐인 진단 채널, 새 P/Invoke 없이는 구현 불가, 테스트는 BLOCKED_BY_MISSING_API)이며 보호 동작의 안전성 결함이 아니다. 보호 쪽은 전경 경합 테스트(`ForegroundHookRaceTests` 나머지, `ForegroundAnnouncementTests`)와 격리 QA의 전경 왕복 관측으로 다룬다. 0.4.2로 이월한다.

## 0.4.1-beta 실제 지원 범위와 §15 #1 (최종 결정 대기)

'지원 corpus'는 탐지기별 테스트 fixture로 정의한다(Controller 승인 2026-12-10). fixture 밖 입력의 재현율은 주장하지 않으며, 아래 미검증·누락 사례는 Known Issues 기재만으로 면제하지 않고 출시 지원 범위 결정에 연결한다.

| 경로 | 검증 상태 | 출시 지원 범위에 대한 결정 |
|---|---|---|
| ChatGPT Windows Desktop(복사 → 보호본 기록·read-back) | 격리 QA에서 관측(양성 경로, 보호·결정창·잠금·종료) | 지원 범위에 포함 |
| 비지원 앱, MSIX Claude | 비개입 관측(`Copied from unsupported app, not scanned`), MSIX Claude는 설계상 미지원 | 지원하지 않는다고 명시 |
| Claude Desktop(비패키지, Anthropic, PBC 서명) | 코드·테스트만. 실제 양성 경로 NOT_RUN(해당 설치 없음) | **결정됨(2026-12-10): "구현됨·실기기 미검증"으로 한정.** README 지원 범위에 같은 문구를 넣었고 검증 완료로 서술하지 않는다 |
| Chrome 웹(chatgpt.com 등 5개 origin) | 확장 프로그램 테스트 61/61, 공식 Web Store 게시본(ID `aieobgphcpmkfnhadocdhenigmackboo`, 0.3.2) 확인. 실제 브라우저 최소 확인(1회)은 아직 결과가 없다 | **결정됨(2026-12-10): 최소 확인 결과가 PASS로 기록되기 전까지 "구현됨·실기기 미검증"으로 한정**(README 반영). PASS 시 해당 서술만 "관찰됨"으로 상향하고, BLOCKED/FAIL이면 한정 표기를 유지하며 FAIL의 원인은 별도 결함으로 다룬다 |
| 전송 차단·composer 검증 | 제품 범위 밖(clipboard-first) | 지원하지 않는다고 명시(A-1 OPEN) |

**공개 전 확인 항목(Controller 지정):** Microsoft 구성요소의 라이선스와 최종 사용자 동의 요건(`licenses\MICROSOFT-COMPONENTS.txt`, 두 Microsoft 라이선스 전문, 면책 의무의 수용)은 공개 Release 전에 Controller가 확인한다. 확인 전에는 공개하지 않는다.

누락·한계(공개 대상): 시크릿·토큰은 인식되는 키 이름이 있을 때만 탐지, 일본 주소 경계 한계(docs/japan-pack.md), O-3 점유 ≥0.9초에서 원문 잔존, 클립보드 쓰기 실패 시 원문 잔존 가능.

## 최종 처분: 문서상 지원 범위와 실제 실행 범위, §15 잔여 조건, Microsoft 라이선스 (2026-12-10)

**문서상 범위 ≠ 실행 범위.** 위 지원 범위 표의 "구현됨·실기기 미검증"은 검증 상태와 이 프로젝트의 주장 범위를 한정하는 표기이며, 제품의 실행을 막지 않는다. 비패키지 Claude Desktop과 Chrome 웹 경로는 신원·인증 조건을 만족하면 코드가 그대로 처리한다(비활성화하는 코드 변경은 하지 않았다). 따라서 사용자는 미검증 경로에서도 보호가 동작할 수 있으나, 그 동작은 이 릴리스가 보증하는 범위가 아니다. 반대로 지원 대상이 아닌 앱(MSIX Claude, 서명이 다른 앱 등)은 코드가 처리하지 않는다.

| 항목 | 최종 처분(공개 베타) |
|---|---|
| §15 #1 | clipboard-first 범위만 주장. 전송 차단 없음(A-1 OPEN). 검증된 경로는 ChatGPT Desktop뿐, 나머지는 위 한정 표기 |
| §15 #2 | O-3 OPEN 공개, 재시도 확장 0.4.2 이후 |
| §15 #3 | 탐지기별 fixture 범위만 주장, fixture 밖 재현율 미주장 |
| §15 #4, #5 | Verified = clipboard write/read-back만. 실기기 검증은 ChatGPT Desktop 경로에서 관찰, 그 밖은 위 한정 |
| §15 #6 | stale 결과 거부: 코드·회귀 테스트·QA 관찰(Protect All 15/15, 쓰기 37/37 대응). 과거 관측 원인은 UNKNOWN(OPEN) |
| §15 #7 | 진단 ON 두 라운드 로그에서 원문 0건. 진단 OFF 경로 전체의 원문 부재는 증명하지 않음 |
| §15 #8, #9 | 자동 updater 없음(런타임 TCP/UDP 0 관찰). 수동 릴리스 무결성은 최종 ZIP의 SHA-256·ProductVersion·DLL 해시로 확인 |
| §15 #10 | 기준 빌드 94de337, Working Set 목표 초과는 기록·이월 |
| §15 #11 | 잠금 시 결정·grant·대기 참조 무효화 관찰, 트레이 문구 유지(현행 정책) |
| §15 #12 | 94de337 빌드에서 관찰(PASS), 최종 후보에서 재실행 안 함 |
| W1b, A2, R-1, retained handles, T69-A | 이월/OPEN 유지, PASS 처리하지 않음 |
| **Microsoft 구성요소 라이선스** | **공개 Release 전 Controller 확인 필수**(.NET Library License·Windows SDK License의 최종 사용자 동의 요건, 면책 의무 수용). 확인 전에는 공개하지 않는다. 자체 포함 배포 형태는 유지 |
| MIT 전환, Dependabot #13/#14 | 보류 |

## 남은 증거 및 공식 결정

- LOG-446에서 확정한 버전별 적용 범위에 대한 실제 검증 및 #8/#9 자동 updater 부재 증거
- #10 필수 성능 검증과 세부 측정 방법 확정
- 일본 활성화 기록 검증 불가 상태의 표시 및 실제 보호 동작 검증
- O-3 및 W1b, A2, R-1, retained handles 등 잔여 위험의 출시 영향 판단. 자동 이월 또는 PASS 처리하지 않는다.
