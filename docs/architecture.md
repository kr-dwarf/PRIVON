# Architecture

## Canonical Protection Path (0.1)

PRIVON 0.1의 canonical protection path는 **Clipboard-first protection**으로 확정한다. 이 결정은 Phase 0 기술 스파이크(`tools/UiaInspector`, 실행 중인 ChatGPT Windows 앱 대상 실측)의 결과에 근거한다.

### 검증된 경로 (PASS)
- ChatGPT Windows 앱 식별 (일반 사용자 권한, UI Automation)
- composer 탐색 및 텍스트 읽기
- Clipboard 변경의 event-driven 감지 (`AddClipboardFormatListener` / `WM_CLIPBOARDUPDATE`)
- Clipboard 원문 → 보호본 치환 (`GetClipboardSequenceNumber` 기반으로 처리 도중 사용자의 재변경을 감지해 덮어쓰지 않음)
- 치환 직후 read-back 검증
- 사용자가 직접 Ctrl+V 했을 때 보호본만 composer에 존재함을 확인
- 한글 / 여러 줄 / 이모지 보존
- `RegisterHotKey(VK_RETURN)` 기반 Enter interception — 전용 owner thread에서만 Register/UnregisterHotKey를 호출하는 구조로 lifecycle 문제(다른 앱 Enter를 삼키는 leak)를 해소하고, 정상 종료 시 hotkey가 확실히 해제됨을 실측으로 확인

### 채택하지 않는 경로 (FAIL)
- UI Automation을 통한 composer 직접 쓰기 (`ValuePattern.SetValue`, 포커스+합성 입력 등 시도했으나 이 앱에서 신뢰성 있게 동작하지 않음)
- Transparent overlay 기반 Send 버튼 click shield (버튼 위치 추적 자체는 정확했으나, 클릭 차단이 반복 실측에서 계속 실패함)

### Enter interception을 핵심 경로에 결합하지 않는 이유
Enter 단독 전송 차단은 기술적으로 PASS했지만, 마우스로 Send 버튼을 클릭하는 경로는 차단할 수 없다(위 FAIL 참고). 두 경로 중 하나라도 뚫리면 "direct typing 전체를 보호한다"고 주장할 수 없으므로, Enter interception을 0.1의 핵심 보호 경로에 억지로 결합하지 않는다. 구현 자체(owner-thread 기반 register/unregister lifecycle)는 향후 재검토를 위한 기술 자산으로 보존한다.

## 0.1 범위에서 제외되는 것
- Composer에 대한 PRIVON의 직접 쓰기(작성)
- 마우스 Send 클릭을 포함한 direct typing 경로의 완전 차단

## 정정 및 보충 (0.4.0) — 위 결정은 변경하지 않는다

- Clipboard-first가 canonical protection path라는 결정과 그 범위는 그대로이다. Send 차단은 이 제품의 기능이 아니다.
- "채택하지 않는 경로"의 "Transparent overlay 기반 Send 버튼 click shield"는 WPF overlay 실측(4/4 실패)을 가리킨다. 이후 Native Win32 shield는 대상이 정상 식별되는 동안 조건부로 성공했으나, Combined Stress에서 UIA 탐색 공백 중 마우스 전송 2건이 실제로 누출되었다(자세한 수치는 `threat-model.md`의 보충 참고). 따라서 "마우스 Send 클릭을 포함한 direct typing 경로의 완전 차단"은 여전히 0.1 범위 밖이다.
- "Enter interception을 핵심 경로에 결합하지 않는 이유"도 그대로 유효하다. 스파이크의 핫키 등록과 shield 표시는 UIA 판정에 의존하며, 판정 실패 시 해제되는(fail-open) 구조이다.
- 스파이크 코드(`tools/UiaInspector`)는 기술 자산으로 보존되어 있을 뿐 제품이 아니다. 출고 어셈블리에는 전송 통제 코드가 없다.
- 전송 통제의 후속 검증 방향과 합격 조건은 [Send Guard Proof Contract](send-guard-proof-contract.md)에 있다. 그 계약은 구현 승인이 아니다.

## 정정 및 보충 (0.4.1) — 위 결정은 변경하지 않는다

- Clipboard-first가 canonical protection path라는 결정과 그 범위는 그대로이다. Send 차단은 이 제품의 기능이 아니다.
- 일본 pack: `Privon.JpProductIntegration` 어셈블리가 미국 owner 위에 얹히는 구조이다. detector 레지스트리와 `PiiType`은 append-only로 확장되었다고 [japan-pack.md](japan-pack.md)가 기록한다. 일본 pack은 명시적 opt-in(기본 OFF)이며 자세한 범위는 같은 문서에 있다.
- 전경 전환(ALIGN): 전경 알림은 힌트이며 인증은 항상 새 캡처와 기존 대상 게이트로 한다. 작업은 generation과 clipboard sequence에 묶여 오래된 결과는 거부된다.
- O-3: 처리기(`ProcessWithAutoProtect`)가 Level 3가 포함된 복사의 모든 보호 대상을 한 번의 쓰기 계획으로 만들고, 코디네이터가 guarded write와 read-back으로 적용한다. 결정 흐름은 Level 1만 있는 경우와 쓰기 실패 대체 경로로 남아 있다.
- composer 검증: 없다. 0.6.0까지 있던 `ClipboardComposerVerifier`(비교 대상 등록만 하고 `VerifyAsync`를 부르는 곳이 없었다)와 입력창 읽기(`ComposerTextReader`)는 0.6.1에서 제거했다. `Verified`는 clipboard 수준이다.
- 출고 산출물: 수동 배포 ZIP과 SHA-256이며 자동 updater, 코드서명, manifest는 포함되지 않는다.

## 정정 및 보충 (0.5.0) — 위 결정은 변경하지 않는다

- 검출 라이브러리는 그대로 호출마다 새 `AliasMap`을 쓸 수 있다. 앱 조립은 `Privon.Detection.Restoration.SessionVault` 하나가 번호를 세션 동안 유지하고, 검출 전에 그 세션의 표시를 가린다.
- 원래 값의 쓰기는 `ClipboardChangeMonitor.WritePrivateTextIfSequenceMatchesAsync`(제외 형식과 PRIVON 표식), 회수는 `ReplacePrivateCopyAsync`(표식이 있을 때만)를 쓴다. 둘 다 기존 쓰기와 같은 소유 스레드와 가드를 거친다.
- 앱: `RestorationController`(동작), `RestorationUiCoordinator`·`RestoreWindow`(화면), `ProtectionPause`. 화면 문구의 한국어는 `KoreanText`·`Ui.T`로 그릴 때만 바꾼다. 계약: [restoration.md](restoration.md).

## 정정 및 보충 (0.5.1) — 위 결정은 변경하지 않는다

- `Privon.Connect`(순수 관리 코드): 보호 사본·내보내기, Claude Code 훅 판정과 설정 편집, 붙여넣기 지문 기록, 훅 중계 프레임. 파일·검출·저장은 앱이 넣어 준다.
- 판정은 앱의 `ClipboardPrivacyProcessor.FindSensitive` 하나다(클립보드와 같은 평가, 표시 부여 없음).
- 훅은 `PRIVON.exe --hook claude-code`가 현재 사용자 전용 명명 파이프로 실행 중인 PRIVON에 전달한다. 전달하지 못하면 종료 코드 2.
- 웹 프로토콜에 `PasteCheck`·`PasteVerdict` 두 메시지(해시와 판정만). 계약: [app-connections.md](app-connections.md).
