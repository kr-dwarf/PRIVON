[English](./README.md) | [한국어](./README.ko.md)

---

# PRIVON

**PRIVON — AI를 쓰기 전, 개인정보 보호를 켜다.**

[![CI](https://github.com/kr-dwarf/PRIVON/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/kr-dwarf/PRIVON/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/kr-dwarf/PRIVON?include_prereleases&label=release)](https://github.com/kr-dwarf/PRIVON/releases)
[![License](https://img.shields.io/github/license/kr-dwarf/PRIVON)](./LICENSE)

### 한눈에 보기

- **무엇:** 복사한 텍스트 속 개인정보를, 지원되는 AI 대상에 직접 붙여넣기 전에 PC 안에서 보호하는 Windows용 로컬 우선 프라이버시 도구입니다.
- **실행 환경:** Windows 11 x64. 설치 프로그램·자동 업데이트·계정이 없는 휴대용 ZIP입니다. 모든 처리는 PC 안에서 이루어집니다.
- **범위:** 클립보드 우선입니다. 붙여넣기와 전송은 사용자가 직접 하며, PRIVON은 전송을 막지 않고 AI 앱 입력창에 최종적으로 무엇이 들어가는지는 보장하지 않습니다.
- **지원하지 않는 동작·알려진 한계:** [PRIVON이 보장하지 않는 것](#privon이-보장하지-않는-것)과 [검증 현황](#검증-현황)을 보세요. 예: 시크릿/토큰은 인식되는 키 이름이 있어야 탐지하고, Claude Desktop은 비패키지·Anthropic 서명 빌드여야 하며, 보호 쓰기가 실패하면 원문이 클립보드에 남을 수 있습니다.
- **국가 팩:** 미국·일본·영국 탐지는 선택 사항이며 직접 켜기 전에는 꺼져 있습니다. 브라질 탐지(같은 규칙)는 v0.4.3-beta에서 새로 추가되었으며, v0.4.2-beta 이하에는 브라질 팩이 없습니다. 인도 탐지(같은 규칙)는 v0.4.4-beta에서 새로 추가되었으며, v0.4.3-beta 이하에는 인도 팩이 없습니다.
- **상태:** 베타. 이 문서는 2026년 12월 17일(KST) **pre-release**로 공개된 v0.4.4-beta 계열을 설명합니다. 무엇이 검증되었고 무엇이 아닌지는 [공개 기록](#공개-기록)과 [검증 현황](#검증-현황)을 보세요. 위 배지는 CI와 최신 공개 릴리스의 실제 상태를 보여 줍니다.

> PRIVON은 실사용 환경에서의 검증을 위해 배포되는 공개 베타입니다. 1.0 수준의 안정성을
> 보장하지는 않습니다. 이 문서는 v0.4.4-beta 릴리스 계열을 설명하며, 이 계열은 pre-release로
> 공개되었으나 릴리스 검증이 끝나지 않았습니다([검증 현황](#검증-현황) 참고). 이전 버전인
> v0.3.2-beta, v0.4.0-beta, v0.4.1-beta, v0.4.2-beta, v0.4.3-beta는 이미 GitHub에 공개되었습니다(아래 공개 기록 참고). 실제로 공개된 릴리스는
> [GitHub Releases](https://github.com/kr-dwarf/PRIVON/releases) 페이지에서 확인하세요.
> 검증된 상태는 [공개 기록](#공개-기록)을 참고하세요.

---

## PRIVON 소개

PRIVON은 Windows용 로컬 우선(local-first) 개인정보 보호 유틸리티입니다.

- 클립보드에 복사한 텍스트에 전화번호·주민등록번호 등 지원되는 개인정보 패턴이 포함되어
  있으면, 지원되는 AI 대상에 직접 붙여넣기 **전에** 클립보드 안에서 로컬로 감지·보호합니다.
  현재 허용된 ChatGPT·Claude 데스크톱 ID와 [지원 범위](#지원-범위)에 적힌 정확한 Chrome
  웹사이트가 여기에 포함됩니다.
- 모든 처리는 사용자의 PC 안에서만 일어납니다. 클립보드 내용이 외부 서버로 전송되지
  않습니다.
- PRIVON은 계속해서 **한국어(KR) 사용 환경**과 **클립보드 경로**를 우선 지원합니다.
  데스크톱과 브라우저 ID를 좁고 엄격하게 인증하므로 이름만 비슷한 실행 파일이나 허용되지 않은
  웹사이트는 인정하지 않습니다. 지원되지 않거나 불확실한 ID는 fail-closed로 동작합니다.

---

## 30초 시작하기

개발 도구나 명령어 없이, 아래 단계만으로 바로 사용할 수 있습니다.

1. GitHub Release 페이지에서 최신 `PRIVON-*-win-x64.zip` 파일을 내려받습니다.
2. 내려받은 zip 파일을 마우스 오른쪽 버튼으로 클릭 → **압축 풀기(Extract All)** 를 선택합니다.
3. 압축이 풀린 폴더에서 `PRIVON.exe` 를 더블클릭해 실행합니다.
4. 화면 오른쪽 아래 알림 영역(트레이)에 PRIVON 아이콘이 나타나면 정상적으로 실행된
   것입니다.
5. 지원되는 데스크톱 앱을 평소처럼 사용하세요. Chrome 웹 지원을 사용하려면 승인된 PRIVON
   Chrome 확장 프로그램을 설치한 뒤 Settings에서 표시되는 **Connect Chrome**을 직접
   선택해 연결을 완료하세요.

> PRIVON은 현재 활성 창이 허용된 데스크톱 ID이거나, 인증된 Chrome 확장 연결을 사용하는
> 정확한 지원 origin일 때만 동작합니다. 다른 애플리케이션과 웹사이트는 허용되지 않습니다.

---

## 예시

아래는 실제 개인정보가 아닌 **가상의 예시**입니다.

**복사한 원문**

```
문의 전화 010-1234-5678
```

**PRIVON이 보호한 클립보드 내용**

```
문의 전화 [전화번호1]
```

붙여넣기 전에 클립보드 자체가 바뀌므로, ChatGPT에는 원문 전화번호가 아닌 보호된 형태로
전달됩니다.

---

## 지원 범위

- Windows 11 (64비트, win-x64) — v0.4.4-beta의 QA 대상입니다(릴리스 검증은 끝나지 않았습니다. 검증 현황 참고).
  이전 베타 릴리스는 Windows 10 / 11로 기록되었으며, v0.4.4-beta에 대해 Windows 10 검증을
  새로 주장하지 않습니다.
- 데스크톱 대상: 현재 허용된 **ChatGPT Windows Desktop Microsoft Store 패키지 ID**와
  인증된 **Claude Desktop** 앱: 패키지가 아닌(MSIX/Store가 아닌) Claude 실행 파일 중 Authenticode
  서명이 신뢰되고 서명자가 "Anthropic, PBC"인 것만 해당합니다. MSIX/Store 패키지로 설치된 Claude
  Desktop, 서명이 없거나 다른 서명의 빌드, 이름만 비슷한 실행 파일과 인식되지 않는 ID는 허용하지
  않으며, 그런 앱이 전경일 때 한 복사는 처리되지 않습니다. **검증 상태:** ChatGPT 데스크톱 경로는
  v0.4.1-beta, v0.4.2-beta, v0.4.3-beta와 v0.4.4-beta 후보(영국·브라질·인도 값 포함)에서 실제 기기로 관찰했고, 패키지가 아닌 Claude Desktop 경로는
  **구현되어 있으나 실제 기기에서 검증하지 못했습니다** — 영국·브라질 값이든 그 밖의 값이든 마찬가지입니다(QA에 쓸 해당
  설치가 없었습니다).
- Chrome 웹 대상: 승인된 PRIVON Chrome 확장 프로그램과 인증된 로컬 연결을 통해 접근한
  `https://chatgpt.com`, `https://claude.ai`, `https://gemini.google.com`,
  `https://grok.com`, `https://chat.deepseek.com`만 지원합니다. 다른 origin은 지원하지 않습니다.
  **검증 상태:** 확장 프로그램과 권한 부여 로직은 자동화 테스트로 다루지만, 이 경로는 v0.4.1-beta,
  v0.4.2-beta, v0.4.3-beta, v0.4.4-beta에서 영국·브라질·인도 값이든 그 밖의 값이든 **실제 브라우저로 검증하지 못했습니다** — 구현되었으나 검증되지
  않은 것으로 보세요.
- **위 검증 상태를 읽는 법:** 검증 상태는 무엇이 검증되었고 이 프로젝트가 무엇을 주장하는지를 말할 뿐, 켜고 끄는 스위치가
  아닙니다. 제품은 패키지가 아닌 Claude Desktop 경로와 Chrome 웹 경로를 비활성화하지 않습니다. 전경 신원이나 인증된 Chrome
  탭이 여기에 적힌 조건을 만족하면, 그 경로가 실제 기기에서 검증되지 않았어도 PRIVON은 해당 복사를 처리합니다.
- Microsoft Edge 연동은 사용할 수 없으며 이후 버전으로 연기되었습니다.
- Antigravity는 지원하지 않습니다.
- 한국어(KR) 우선 지원
- 클립보드 경로(Clipboard-first) 우선 지원 — 이제 ChatGPT로 전환하기 전에 복사해 둔
  내용도 포함
- 모든 처리는 로컬에서 수행
- 회원가입 불필요

---

## 지원하는 개인정보 종류

PRIVON이 현재 감지·보호를 시도하는 항목은 다음과 같습니다.

- 전화번호
- 이메일
- 주민등록번호
- 카드번호
- 계좌번호
- 인식되는 키 이름이나 헤더 바로 옆에 있는 시크릿/토큰형 값 (예: `password=`, `api_key=`,
  `client_secret=`, `Authorization: Bearer ...`). 앞에 그런 키 이름이 없는 단독 벤더 형식 키·토큰
  (예: `sk-...`, `ghp_...`, `AKIA...` 문자열 하나)은 탐지하지 **않습니다**.
- IP 주소
- MAC 주소
- GPS/위치 좌표

미국·일본·영국 항목은 별도의 선택 기능입니다.
[미국](#미국-개인정보-탐지-선택-사항-기본-꺼짐), [일본](#일본-개인정보-탐지-선택-사항-기본-꺼짐),
[영국](#영국-개인정보-탐지-선택-사항-기본-꺼짐) 탐지를 참고하세요.
v0.4.3-beta에는 네 번째로
[브라질](#브라질-개인정보-탐지-선택-사항-기본-꺼짐)이 추가되었고, v0.4.4-beta는 다섯 번째로
[인도](#인도-개인정보-탐지-선택-사항-기본-꺼짐)를 더합니다.

> 위 항목이라도 문맥에 따라 놓치거나 다르게 판단될 수 있습니다. PRIVON은 "완벽한 탐지"를
> 목표로 하지 않으며, 아래 [PRIVON이 보장하지 않는 것](#privon이-보장하지-않는-것)을 함께
> 확인해 주세요.

---

## 확인이 필요한 경우 (NeedsDecision)

민감도가 가장 높은 값(Level 3)은 곧바로 보호합니다. 복사한 내용에 Level 3 값이 하나라도
있으면, PRIVON은 사용자의 결정을 기다리지 않고 그 복사에서 정책상 보호하거나 확인을 요청할
모든 값(Level 1·2·3)을 한 번의 검증된 쓰기로 보호합니다(0.4.1, 지원되는 AI 앱이 전경일
때만). 정책이 그대로 두는 값은 그대로 남습니다. 설정에서 끈 항목, 신뢰하거나 예외로 지정한
값, 신뢰도가 낮은 Level 1 탐지가 여기에 해당합니다.

PRIVON은 원문을 저장하지 않으며 복원하거나 "이번만 원문 사용"을 하는 동작도 없습니다.
복사한 내용을 처리하는 동안 원문은 메모리에 있고, 보호본을 쓰는 동안에는 쓰기가 실패했을 때
클립보드를 원래대로 되돌리기 위해 롤백용 복사본을 잠시 보유합니다. 보호본을 안전하게 만들 수
없으면(예: 보호해야 할 값에 정규형이 없는 경우) PRIVON은 아무것도 쓰지 않고 오류 상태를
표시합니다. 이때 원문은 클립보드에 남아 있으며 트레이 상태가 그렇게 표시합니다.

확인이 계속 필요한 값(Level 1 단독)은 곧바로 치환하지 않고, 사용자에게 확인 창을 띄워
직접 결정하도록 합니다. 자동 보호가 보호본을 쓰지 못했을 때(예: 재시도 기간 중 일부 동안
클립보드가 사용 중) 같은 복사 내용이 그대로임이 확인되면 이 창이 대체 수단으로 나타납니다.
이때는 사용자가 보호하기 전까지 원문이 클립보드에 남아 있으며 트레이 상태가 그렇게 표시합니다.
"같은 복사임을 확인"하는 단계는 마지막 재시도 뒤에 클립보드를 새로 읽는 것입니다. 그 순간에도
클립보드가 계속 사용 중이면(예: 다른 프로그램이 재시도 기간보다 오래 잡고 있는 경우) 같은
복사임을 증명할 수 없으므로 아무것도 제안하지 않고, 원문은 클립보드에 남으며 트레이 상태가
보호되지 않았음을 표시합니다. 복사 내용이나 전경 앱이 바뀌었거나 PRIVON이 중지된 경우도
마찬가지입니다.

이 확인 창이 제공하는 동작은 **모두 보호(Protect All)** 한 가지뿐입니다. 버튼을
누르면 확인이 필요한 항목이 모두 보호된 뒤 창이 닫힙니다.

확인 창에는 "Personal information detected. Select Protect All to protect the clipboard
content."라고 표시됩니다. 현재 PRIVON의 화면 문구(Settings, 트레이 메뉴, 이 창)는 영어로
표시되며, 한국어/영어 선택 기능은 별도로 제공할 계획입니다.

---

## 설정(Settings)

PRIVON 트레이 아이콘을 마우스 오른쪽 버튼으로 클릭 → **Settings** 를 선택하면 설정 창이
열립니다. 현재 실제로 동작하는 기능:

- 전화번호(Phone) 보호 켜기/끄기
- 이메일(Email) 보호 켜기/끄기
- 전화번호 또는 이메일에 대한 정확한 값 예외(exact-value exception) 추가/삭제 (절대
  보호하지 않을 특정 값)
- 보호 범위를 기본값(모든 항목 켜짐)으로 초기화
- 예외 목록 초기화
- 미국·일본·영국 개인정보 탐지 켜기/끄기 (각각 직접 켜기 전에는 꺼져 있습니다. 아래 참고). v0.4.3-beta는 브라질에, v0.4.4-beta는 인도에 같은 스위치를 더합니다.
- 설정한 값은 로컬에 저장되며 재시작 후에도 유지됩니다
- PRIVON의 암호화된 로컬 저장소를 현재 사용할 수 없는 경우, 설정 변경이 저장된 것처럼
  거짓으로 표시하지 않고 이 저하된(degraded) 상태를 정직하게 보여줍니다

아직 동작하지 않는 기능: 선택 국가 팩을 제외하면 이름(Name)·주소(Address)·회사(Company)는 탐지기가
없어서 그 자체의 설정 항목이 없습니다. 설정에는 이미 적용한 변경을
되돌리는 Undo/Restore 기능이 없습니다 — 초기화는 기본값으로 되돌릴 뿐, 이력을 단계별로
되돌리지 않습니다.

### 미국 개인정보 탐지 (선택 사항, 기본 꺼짐)

미국 탐지는 새로 설치해도, 업데이트해도 **자동으로 켜지지 않습니다.** 켜려면 Settings에서
**Country Scope** 항목의 **United States personal information detection** 체크박스를 직접
선택합니다. 켜기 전에는 트레이 메뉴에 "U.S. Detection: Not Enabled (Korean and Global
detection remain active)"가 표시되고 미국 탐지기는 실행되지 않습니다. 켜면 미국 SSN/ITIN/ATIN,
MBI, SEVIS, 여권, A-Number, I-94, 운전면허·주 ID, 은행 계좌, 전화번호, 주소, 이름도 탐지합니다.
한 번의 복사에서 민감도가 가장 높은 값을 어떻게 처리하는지는 위의 "확인이 필요한 경우"에 설명되어 있습니다. 체크를 해제하면 다시
꺼지고, 어느 쪽이든 한국·Global 탐지는 영향을 받지 않으며 선택은 재시작 후에도 유지됩니다.

- "U.S. Detection: 13/13 Ready (Verified Official Sources)"는 탐지기와 공식 자료가 실행
  준비되었다는 뜻일 뿐, 복사한 내용이 보호되었다거나 전송이 안전하다는 뜻이 아닙니다.
  이 "Verified"는 공식 자료에 관한 것이며, 보호 상태의 "Last rewrite to protected form verified"와는 무관합니다.
- 저장된 활성화 기록이나 공식 자료를 PRIVON이 검증하지 못하면 미국 탐지는 꺼진 채로
  유지되고 Settings와 트레이가 그렇게 표시합니다("Enablement Record Unverifiable" /
  "Unavailable"). 이는 사용자가 끈 것이 아니며, Settings에서 다시 켤 수 있습니다.
- 미국 값에 대해서도 PRIVON이 쓰는 대체 라벨은 여전히 한국어입니다(예: 전화번호는
  `[전화번호1]`). 현재 동작입니다.

### 일본 개인정보 탐지 (선택 사항, 기본 꺼짐)

일본 탐지는 새로 설치해도, 업데이트해도 **자동으로 켜지지 않습니다.** 켜려면 Settings에서 **Country Scope** 항목의 **Japan personal information detection** 체크박스를
직접 선택합니다. 자체 설정을 가지며 미국 설정, 한국·Global 탐지와 분리되어 있습니다. 켜거나 꺼도 그 설정들은 바뀌지 않습니다(아래의 없거나 손상된 공유 설정 파일의 경우는 예외). 켜면 일본 마이넘버(유효한 검사 숫자가 있는 경우), 여권, 운전면허증,
재류카드 번호, 은행 계좌번호, 휴대전화·IP전화·일반전화 번호, 주소, 라벨이 붙은 이름도 탐지합니다. 이런 번호는 일본어 라벨(예: マイナンバー, 口座番号)이 옆에 있고 공식
자료가 정한 형식과 정확히 맞을 때만 인식하며, 숫자만 이어진 값은 식별번호로 취급하지 않습니다. 민감도가 가장 높은 값(Level 3)은 같은 복사에서 정책상 보호하거나 확인을 요청할 모든 값과 함께
곧바로 보호되며([확인이 필요한 경우](#확인이-필요한-경우-needsdecision) 참고), 확인 창은 이 자동 쓰기가 실패했을 때의 대체 수단일 뿐입니다. 체크를
해제하면 다시 꺼지고 선택은 재시작 후에도 유지됩니다. 저장된 활성화 기록을 PRIVON이 검증하지 못하면 일본 탐지는 꺼진 채로 유지되고 Settings와 트레이 메뉴의 "Japan Detection" 줄이 그렇게 표시합니다(이 줄은 v0.4.1-beta에서 추가되었고, v0.4.2-beta 후보의 격리 QA에서 "Not Enabled", "On (configured)", "Off (enablement record unverified)" 상태를 관찰했습니다). 이 줄은 저장된 설정만 보여 줍니다(예: "Not Enabled", "Off (your setting)", "On (configured)",
"On (saved setting unverified)", "Off (enablement record unverified)"). 탐지기가 실행 중이라거나, 복사한 내용이 보호되었다거나, 전송이 안전하다는 뜻이 아닙니다. "Not Enabled"는 검증된 활성화 기록을 찾지 못했다는 뜻이며, 한 번도 켠 적이 없다는 증거는 아닙니다.
여러 국가의 활성화 기록과 켜기/끄기 설정은 공유 파일에 저장됩니다. 없거나 손상된 파일 위에 설정을 저장하면 그 파일이 통째로 교체되어 다른 국가의 저장된 항목이 사라질 수 있으며, PRIVON은 자동으로 복구하거나 다시 켜지 않습니다.
탐지하는 것과 하지 않는 것은 [docs/japan-pack.md](docs/japan-pack.md)에 정리되어 있습니다.

### 영국 개인정보 탐지 (선택 사항, 기본 꺼짐)

영국 탐지는 새로 설치해도, 업데이트해도 **자동으로 켜지지 않습니다.** 켜려면 Settings에서 **Country Scope** 항목의
**United Kingdom personal information detection** 체크박스를 직접 선택합니다. 자체 설정을 가지며 미국·일본 설정,
한국·Global 탐지와 분리되어 있습니다. 이전에 복사한 내용을 다시 검사하지 않습니다.

| 값 | PRIVON이 인식하는 조건 |
|---|---|
| National Insurance number | 공식 접두·접미 규칙. 라벨이 있든 없든 탐지 |
| NHS 번호, Health and Care 번호 | 라벨과 유효한 검사 숫자 |
| 스코틀랜드 CHI 번호 | 라벨, 앞부분의 날짜, 유효한 검사 숫자 |
| Unique Taxpayer Reference (UTR) | 라벨 |
| 영국 여권번호 | `passport` 라벨 |
| 운전면허번호 | 그레이트브리튼: 라벨이 있으면 곧바로 보호, 없으면 먼저 확인. 북아일랜드: 라벨 필요 |
| 은행 정보 | 라벨이 붙은 계좌번호 또는 sort code, 하이픈 sort code 뒤의 계좌번호, GB IBAN |
| 전화번호 | `+44` 형식, `07` 휴대전화, `01`/`02`/`03` 번호(구분 기호 없이 쓴 유선번호는 라벨 필요) |
| 주소 | 한 줄에 쓴 번지·도로명·우편번호 |
| 이름 | 이름 라벨 또는 Mr, Dr 같은 경칭(경칭과 일반 `name:`은 먼저 확인) |

**탐지하지 않는 것:** 라벨 없는 NHS·CHI·Health and Care·UTR·계좌번호, 단독 우편번호, 이민 식별자, 라벨·경칭 없는 이름,
회사·VAT 번호, 문장의 의미(예: 건강 상태 서술).

**근거와 그 한계:** `01`/`02`/`03` 번호 구조, 우편번호 형식, 라벨 없는 GB 면허번호에 쓰는 날짜 배열, 계좌·sort code 형태,
IBAN 규칙은 1차 출처로 대조하지 않았습니다. NHS/Health and Care 검사 숫자와 휴대전화 대역은 공식 페이지를 2차로 확인한
결과에 근거합니다. [docs/uk-pack.md](docs/uk-pack.md)를 참고하세요.

**알아 둘 점:**

- 날짜와 시각은 전화번호로 읽지 않으며, 숫자가 우연히 날짜·시각처럼 생긴 번호는 전화 라벨이 있거나 `+44`로 시작하거나 `02x`
  번호이면 읽습니다. 그 어느 것도 없으면 다른 접두 뒤의 날짜 모양 숫자는 날짜로 봅니다. 드문 문자열 일부는 여전히 번호로
  읽습니다: `01 12 26 1030`, `01-12 103000`, `0730 08.45 100`. 번호 뒤에 쓴 날짜·시각·수량은 그대로
  남습니다(`01632 96012 1 Dec`, `01632 96012 2 people`). 다만 10자리 `01` 번호 뒤의 한 자리 숫자가 번호의 일부일 수 있는
  경우(뒤에 아무것도 없거나 하이픈·점으로 붙은 경우)에는 번호와 함께 가립니다. 반대로 끝 한 자리를 띄어 쓰고 뒤에 말이 오는
  번호(`01632 96012 1 please`)는 영국의 통상 표기가 아니며, 그 한 자리가 원문에 남습니다.
- 영국 탐지를 꺼도 영국 모양의 값이 반드시 그대로 남는 것은 아닙니다. 같은 모양을 읽는 다른 탐지기가 보호합니다:
  미국 팩(여권번호, 전체 이름) 또는 한국 전화번호 규칙(한국 휴대전화처럼 시작하는 CHI 번호). 이는 추가 보호이며 보호
  실패가 아닙니다.
- 세 국가의 기록은 파일을 공유합니다. 기록이 손상되면 모든 국가 팩이 꺼집니다. 하나를 다시 켜도 나머지는 꺼진 채이므로
  **세 스위치를 모두 확인하세요.**
- 트레이 메뉴의 "UK Detection" 줄은 저장된 설정만 보여 주며, 복사한 내용이 보호되었다는 뜻이 아닙니다.

### 브라질 개인정보 탐지 (선택 사항, 기본 꺼짐)

> **v0.4.3-beta에서 새로 추가되었습니다**(작업 패키지 BR-WP01, pre-release로 공개). v0.4.2-beta 이하에는 없습니다.

브라질 탐지는 새로 설치해도, 업데이트해도 **자동으로 켜지지 않습니다.** 켜려면 Settings에서 **Country Scope** 항목의
**Brazil personal information detection** 체크박스를 직접 선택합니다. 자체 설정을 가지며 미국·일본·영국 설정,
한국·Global 탐지와 분리되어 있습니다. 이전에 복사한 내용을 다시 검사하지 않습니다. 숫자열은 길이만으로는 식별자로 읽지 않습니다.

| 값 | PRIVON이 인식하는 조건 |
|---|---|
| CPF | 유효한 검사 숫자. 라벨(CPF, CIN, Pix 등)이 있거나 `NNN.NNN.NNN-NN` 형식이면 곧바로 보호. **라벨 없이 혼자 선 11자리는 먼저 확인** |
| CNPJ (숫자형·영숫자형) | 유효한 검사 숫자, 그리고 대문자 마스크 `XX.XXX.XXX/XXXX-NN` 또는 라벨 |
| CNS(건강 카드), PIS/PASEP/NIS | 라벨과 유효한 검사 숫자 |
| CNH(운전면허), RG, 여권 | 라벨 |
| Pix 키 | Pix 라벨 옆의 UUID, 또는 한 줄 전체의 "copia e cola" 문자열 |
| 은행 정보 | 라벨이 붙은 계좌 또는 지점(agência), 또는 둘을 함께 쓴 경우 |
| 전화번호 | `+55`, `(DD)`, `DD NNNNN-NNNN`. 지역번호가 없으면 전화 라벨 뒤에서만 |
| 주소 | 한 줄에 쓴 도로 유형·이름·번지. "CEP" 옆의 CEP 단독은 먼저 확인 |
| 이름 | 이름 라벨 또는 직함 표현(단독 "Nome"이나 경칭은 먼저 확인) |

**탐지하지 않는 것:** 라벨 없이 숫자만 이어 쓴 CNPJ·전화번호, 라벨 없이 다른 곳에 반복된 라벨 필수 식별자(11자리 값만 따라가
찾습니다), 라벨·경칭 없는 이름, 소문자 주소, 브라질 IBAN·유권자·근로수첩 번호, 문장의 의미.

**알아 둘 점:**

- **라벨 없는 CPF는 먼저 묻습니다.** 임의의 11자리 수 약 1 %가 우연히 CPF 검사 숫자를 통과해 확인 대상이 됩니다(주문번호,
  붙여 쓴 전화번호 등). 무관한 11자리 수가 10개 든 복사는 약 10 %의 확률로 묻습니다. 이 비율은 합성 숫자로 잰 것이며 실제
  사용에서의 비율은 모릅니다. 복사에 Level 3 값이 없으면 **결정할 때까지 그 안의 아무것도 바뀌지 않으며** 전화번호도
  마찬가지입니다. Level 3 값이 있으면 라벨 없는 CPF를 포함해 모두 곧바로 보호됩니다(기존 동작,
  [확인이 필요한 경우](#확인이-필요한-경우-needsdecision) 참고).
- **근거와 한계:** CPF·PIS·CNS 검사 숫자는 발급 기관이 아니라 건강보험 규제기관(ANS)의 검증 루틴에 근거합니다. CNH 검사 숫자
  규칙은 공개되어 있지 않아 적용하지 않습니다. [docs/br-pack.md](docs/br-pack.md)를 참고하세요.
- 네 국가의 기록은 파일을 공유합니다. 기록이 손상되면 모든 국가 팩이 꺼집니다. 하나를 다시 켜도 나머지는 꺼진 채이므로
  **네 스위치를 모두 확인하세요.**
- 트레이 메뉴의 "Brazil Detection" 줄은 저장된 설정만 보여 주며, 복사한 내용이 보호되었다는 뜻이 아닙니다.

### 인도 개인정보 탐지 (선택 사항, 기본 꺼짐)

> **v0.4.4-beta에서 새로 추가되었습니다**(작업 패키지 IN-WP01, pre-release로 공개). v0.4.3-beta 이하에는 없습니다.

인도 탐지는 새로 설치해도, 업데이트해도 **자동으로 켜지지 않습니다.** 켜려면 Settings에서 **Country Scope** 항목의 **India personal information detection** 체크박스를 직접
선택합니다. 다른 국가 설정과 분리된 자체 설정을 가지며, 이전에 복사한 내용을 다시 검사하지 않습니다. 라틴 문자 라벨과 ASCII 숫자만 지원합니다. 힌디어 등 인도 문자의 라벨·숫자·이름은
**지원하지 않으며** 그 문자로 쓴 글은 그대로 둡니다.

| 값 | PRIVON이 인식하는 조건 |
|---|---|
| 아다르(Aadhaar) 번호 | 라벨(Aadhaar, UID 등)과 12자리: 곧바로 보호. **라벨 없이 4자리씩 끊어 쓴 12자리**는 (2차 출처의) 검사를 통과하면 먼저 확인. Masked Aadhaar는 그대로 둡니다 |
| 가상 ID(VID) | 라벨과 16자리 |
| PAN | 10자리 형태(라벨 유무 무관). 개인 PAN은 민감도 최상위 |
| GSTIN, TAN | GSTIN: 15자리 형태(내부 PAN 포함 한 값), TAN: 라벨 |
| 유권자 번호(EPIC), 여권, 운전면허, UPI ID, 은행 계좌 | 라벨과 통상의 형태(여권·운전면허 형태는 공식 문서로 확인하지 못함). 공개 코드인 IFSC는 바꾸지 않음 |
| 전화번호 | `+91`과 10자리, 전화 라벨 뒤의 휴대전화 10자리, 첫 자리 6~9의 `NNNNN NNNNN` |
| 주소 | 집 표기(Flat, House, Plot 등), 이어지는 부분, 6자리 PIN. 단독 PIN은 PIN/Pincode 라벨 뒤에서만 먼저 확인 |
| 이름 | 이름 라벨, 관계어(S/o, D/o, W/o, C/o), 경칭(먼저 확인) |

**알아 둘 점:**

- 4자리씩 끊어 쓴 임의의 12자리 수 약 8 %가 아다르 검사를 통과하므로, 그런 수는 그 근거만으로 바꾸지 않고 **먼저 묻습니다.** 검사 규칙은 2차 출처이며 읽을 수 있었던 UIDAI 페이지에는 없습니다.
  라벨 없이 이어 쓴 12자리는 읽지 않습니다.
- STD 코드로 쓴 유선전화는 `+91`이 없으면 읽지 않습니다(다른 나라 번호를 두 번 읽지 않기 위해).
- **이메일 주소.** 최상위 민감도 값(Aadhaar, PAN, UPI ID 등)이 이메일 주소 안에 있거나 주소와 맞닿으면 이메일 설정과 관계없이 **주소 전체**를 그 값의 자리표시자로 바꿉니다. 민감도가 낮은 값(전화번호, 주소줄)이
  주소와 일부만 겹치면 그 값을 통째로 보호하고 주소의 나머지는 이메일 설정을 따릅니다(이메일을 끄면 `CNPJ: 11.222.333/0001-81@mail.test`는 `CNPJ: [CNPJ1]@mail.test`가 됩니다). 주소 안에 완전히 들어 있으면 이메일 설정을
  따릅니다. 브라질 팩에도 같은 규칙이 적용됩니다(v0.4.3-beta와 이 부분의 동작이 달라집니다). **알려진 한계:** 두 나라의 주소 값이 하나의 이메일 모양 텍스트에 이어 붙으면 `@a.in.` 같은 호스트 조각이 남을 수 있고,
  미국·영국 팩은 주소와 겹치는 값을 주소 전체로 넓히지 않습니다(값은 바뀌지만 주소의 나머지는 바뀌지 않습니다).
- **현황:** 실기기 격리 QA(QA 후보 `in4`, `in5`, 합성 데이터, ChatGPT 데스크톱)에서 위 동작을 확인했습니다. 국가를 켠 뒤 첫 보호가 수 초 걸릴 수 있으며 조사 중입니다.
- 최상위 민감도 값이 없는 복사에서 질문이 대기 중이면 **결정할 때까지 그 안의 아무것도 바뀌지 않습니다**(기존 동작, [확인이 필요한 경우](#확인이-필요한-경우-needsdecision) 참고).
- 다섯 국가의 기록은 파일을 공유합니다. 기록이 손상되면 모든 국가 팩이 꺼지므로 **다섯 스위치를 모두 확인하세요.** 트레이 메뉴의 "India Detection" 줄은 저장된 설정만 보여 줍니다.
  탐지 범위와 공식 근거는 [docs/in-pack.md](docs/in-pack.md)에 있습니다.

### Chrome 연결 및 다시 연결

- **연결되지 않음:** 처음 실행할 때 PRIVON은 읽기 전용 준비 상태 확인을 한 번 수행하고
  **Connect Chrome**을 표시할 수 있습니다. PRIVON 실행이나 Settings 열기만으로 레지스트리나
  manifest를 만들지 않습니다. 연결하려면 사용자가 직접 **Connect Chrome**을 선택해야 합니다.
- **연결됨:** 소유가 확인된 Native Messaging 등록과 manifest가 현재 PRIVON 실행 파일 및
  승인된 확장 프로그램과 일치합니다.
- **연결 업데이트 필요:** 포터블 PRIVON 실행 파일을 옮기면 기존 소유 등록이 이전 경로를
  가리킬 수 있습니다. 알림을 클릭하거나 Settings를 여는 것만으로는 복구되지 않습니다.
  현재 위치를 확인한 뒤 **Reconnect Chrome**을 직접 선택하세요.
- **차단 또는 사용 불가:** PRIVON은 다른 프로그램의 등록을 가져오지 않으며, 출처가 불명확한
  남은 manifest를 조용히 채택하지 않습니다. 확인 실패를 연결 성공으로 표시하지 않습니다.
  충돌 소유자/파일을 먼저 확인하고, 연결을 강제하려고 알 수 없는 등록을 삭제하지 마세요.

Chrome 연결 작업은 Chrome에만 적용됩니다. Edge는 사용할 수 없습니다.

---

## PRIVON이 보장하지 않는 것

PRIVON은 다음을 보장하거나 주장하지 않습니다.

- 임의의 애플리케이션 또는 웹사이트 보호. [지원 범위](#지원-범위)의 정확한 데스크톱 ID와
  Chrome origin만 허용됩니다.
- Edge 또는 Antigravity 보호. 둘 다 현재 지원 범위 밖입니다.
- 완전한 익명화(anonymization)
- 개인정보보호 규제 준수 인증
- 지원 대상으로 명시된 것 이외의 모든 식별정보에 대한 탐지
- ChatGPT와의 네트워크 통신 가로채기/감시
- 메시지 자동 전송
- 키보드로 직접 입력하는 경로(direct composer typing)에 대한 보호, 그리고 어떤 형태의 전송
  차단 — PRIVON이 공식적으로 보장하는 경로는 **클립보드 경로**입니다. PRIVON은 Enter,
  마우스로 Send 버튼 클릭, 붙여넣기, 그 밖의 어떤 전송 방식도 가로채거나 막지 않으며, 출고된
  애플리케이션에는 그런 동작을 시도하는 코드가 없습니다. 이 저장소의 `tools/UiaInspector`는
  연구용 스파이크이고 출고 제품이 아니며, 실측에서 전송을 안정적으로 막지 못했습니다
  ([docs/threat-model.md](docs/threat-model.md) 참고).
- 지속적인 "안전" 또는 "검증됨" 상태. 트레이 아이콘 툴팁(현재 영어로 표시됩니다)은 PRIVON이
  마지막으로 처리한 클립보드 텍스트의 상태를 보여 주며, 다음 클립보드 변경이 있으면
  바뀝니다(예: "PRIVON — Scanning, not yet protected", "PRIVON — Awaiting your decision, not
  yet protected", "PRIVON — Last rewrite to protected form verified", "PRIVON — Protection
  unconfirmed, original may remain"). "verified"는 PRIVON이 그 클립보드 텍스트를 재작성한 뒤
  다시 읽어 확인했다는 뜻일 뿐, 붙여넣기나 전송이 차단되었거나 안전하다는 뜻이 아니며,
  직접 입력한 내용이나 앞으로 붙여넣을 내용에 대해서는 아무것도 말하지 않습니다. 보호 단계가
  실패하고 그 실패가 몇 초 이상 이어지면 PRIVON은 보호가 확인되지 않았고 원문이 클립보드에
  남아 있을 수 있다는 경고 알림을 한 번 표시하지만, 아무것도 차단하지 않습니다. PRIVON은
  지원하는 애플리케이션에서 복사한 클립보드 텍스트만 검사합니다. 그 밖의 곳에서 복사한
  내용(또는 텍스트가 아닌 내용)은 검사하지 않으며, 툴팁은 검사가 끝났다고 하지 않고 "PRIVON —
  Copied from unsupported app, not scanned"라고 표시합니다. 아직 아무것도 복사하지 않았다면
  "PRIVON — Running, nothing scanned yet"이라고 표시합니다. "검사하지 않음"과 "차단하지
  않음"은 서로 다른 사실이며, 어느 쪽이든 PRIVON은 아무것도 차단하지 않습니다. 항목을 원문
  그대로 두기로 선택하면 툴팁은 "PRIVON — Original kept by choice, item not protected"라고
  표시하며, 이를 처리가 끝났다거나 보호되었다거나 검증되었다고 표현하지 않고 일회 허용이
  사용되었다고도 주장하지 않습니다. 트레이 상태는 표시일 뿐 보장이 아닙니다.
- "붙여넣은 내용이 실제로 보호본과 일치하는지" 확인하는 내부 검증 기능은 존재하지만,
  공개 기능으로 노출되어 있지 않습니다.
- Level 3 자동 보호가 항상 완료된다는 것. 자동 쓰기가 실패하면 보호된 텍스트가 있다고 주장하지
  않습니다. 트레이 상태는 "PRIVON — Protection not fully confirmed" 또는 "PRIVON — Protection
  unconfirmed, original may remain"으로 표시되며 원문이 클립보드에 남아 있을 수 있습니다.
  클립보드를 바꾸지 않은 재시도 가능한 실패가 마지막 재시도까지 이어지고 같은 복사가 여전히 그대로임이
  증명될 때에 한해, 대신 확인 창("PRIVON — Awaiting your decision, not yet protected")을 띄울 수
  있으며 이때 원문은 사용자가 결정할 때까지 클립보드에 남습니다. 원문은 PRIVON의 통제 밖(예:
  Windows 클립보드 기록, 클라우드/동기화 기능, 휴대폰 연동·원격 클립보드 도구, 서드파티 클립보드
  관리자)에도 남을 수 있으며, PRIVON은 그곳에서 원문을 지우지 않습니다. 이 잔여 노출(내부 명칭
  O-3)은 아직 해결되지 않았습니다.
- composer까지 포함한 "검증됨" 상태. v0.4.1-beta, v0.4.2-beta, v0.4.3-beta, v0.4.4-beta에서 "verified"로 표시되는 상태는 클립보드 재작성과
  그 재확인만을 뜻합니다. composer에 들어간 텍스트를 다시 읽거나 대조했다는 보고는 하지 않으며,
  composer 수준의 확인은 공개된 상태 표시에 포함되어 있지 않습니다.

---

## 프라이버시 설계

아래 내용은 현재 소스 코드를 기준으로 합니다. 무엇을 시험했는지는 [검증 현황](#검증-현황)을 보세요.

- 모든 탐지·보호 처리는 로컬에서 수행됩니다.
- PRIVON 자체 코드는 원격 텔레메트리(telemetry)를 전송하지 않습니다. PRIVON 코드 밖의 예외가 하나 있습니다: 단일 파일 릴리스에
  내장된 .NET 런타임은 **Windows 오류 보고(WER) 충돌 보고서**에 추가 런타임 텔레메트리를 넣습니다(Microsoft의 "Windows용 .NET
  라이선스 정보" 문서 기준). 충돌 보고서를 보낼지는 PRIVON이 아니라 Windows가 사용자의 진단·오류 보고 설정에 따라 결정합니다.
  릴리스 ZIP의 `licenses\MICROSOFT-COMPONENTS.txt`를 참고하세요.
- 사용 분석(analytics)을 수집하지 않습니다.
- 서드파티 크래시 리포트 SDK를 사용하지 않습니다.
- 진단 로그에 원문 개인정보(raw PII)를 기록하지 않으며, 진단 로그 자체가 **기본값으로
  꺼져** 있습니다. 일반 사용자가 실행하면 아무 로그 파일도 생성되지 않습니다.
- 로컬 상태(신뢰 목록, 예외 목록 등)는 `%LocalAppData%\PRIVON` 아래 암호화되어 저장됩니다.
- 구현된 범위 내에서, Windows 세션 잠금(Win+L) 시 처리 중이던 민감한 메모리 상태(진행 중인
  확인 대기 상태 등)를 즉시 폐기합니다.

---

## Windows SmartScreen 경고

PRIVON은 아직 코드 서명이 되어 있지 않습니다. 이 때문에 Windows가 "알 수 없는
게시자" 관련 SmartScreen 경고를 표시할 수 있습니다. 이는 정상적인 동작이며, 코드 서명 미적용
소프트웨어에서 흔히 나타나는 안내입니다.

**공식 GitHub Release에서 받은 파일**이라면, 다음과 같이 진행할 수 있습니다.

1. 경고 창에서 **추가 정보(More info)** 를 클릭합니다.
2. **실행(Run anyway)** 을 클릭합니다.

Windows Defender나 SmartScreen 자체를 비활성화할 필요는 없으며, 권장하지도 않습니다.

---

## 종료 방법

작업 표시줄 알림 영역의 PRIVON 트레이 아이콘을 마우스 오른쪽 버튼으로 클릭한 뒤 **Exit** 를
선택하면 프로그램이 종료됩니다. **Exit는 PRIVON을 종료할 뿐, 삭제나 정리를 수행하지 않습니다.**

### 포터블 복사본 삭제와 남는 상태

압축을 푼 폴더를 삭제하기 전에 트레이 메뉴에서 **자동 시작**을 끄세요. 현재 UI는 Chrome
Native Messaging 등록 전체를 제거하는 일반 삭제 기능을 제공하지 않습니다. PRIVON이 다른
프로그램 소유 또는 충돌 상태로 표시한 레지스트리/manifest를 임의로 삭제하지 마세요.

`PRIVON.exe` 또는 폴더만 삭제하면 Windows 자동 시작 등록, Chrome Native Messaging 등록과
manifest, `%LocalAppData%\PRIVON`의 암호화된 로컬 상태, 진단을 켰을 때 생성된 로그, 설치된
Chrome 확장 프로그램과 브라우저 관리 상태가 남을 수 있습니다. 확장 프로그램은 Chrome에서
제거합니다. 로컬 파일과 남은 소유 등록은 수동 정리가 필요할 수 있습니다. v0.4.0-beta 계열(및 v0.3.2-beta)에는 설치
프로그램이나 제거 프로그램이 없습니다.

---

## 자동 시작 (선택 사항)

PRIVON은 Windows에 로그인할 때 자동으로 실행되도록 선택적으로 설정할 수 있습니다.

- **기본값은 꺼짐(off)** 입니다 — 사용자가 직접 켜지 않는 한 PRIVON은 스스로 Windows
  시작프로그램에 등록되지 않습니다.
- PRIVON 트레이 아이콘 메뉴에서 언제든지 켜고 끌 수 있습니다.
- 켜면 현재 사용 중인 Windows 사용자 계정에 대해서만 등록됩니다 — 관리자 권한이 필요하지
  않으며, 같은 컴퓨터의 다른 사용자 계정에는 영향을 주지 않습니다.
- 자동 시작을 켠 상태에서 압축을 푼 PRIVON 폴더를 나중에 옮기거나 이름을 바꾸면, PRIVON은
  자동 시작이 여전히 정상 동작하는 것처럼 잘못 표시하지 않습니다 — 안전한 방향으로 실패하여
  자동 시작이 꺼진 것으로 표시합니다. 새 위치에서 다시 켜면 다시 등록됩니다.

Native Messaging과 자동 시작은 서로 별도의 절대 실행 파일 경로를 저장합니다. PRIVON을
옮긴 뒤에는 Chrome 연결에 **Reconnect Chrome**을 사용하고, 새 위치에서 자동 시작을 직접
다시 설정하세요. 어느 경로도 조용히 자동 복구되지 않습니다.

PRIVON이 이미 실행 중인 상태에서 다시 실행해도 중복 인스턴스가 생기지 않습니다 — 나중에
실행한 쪽은 곧바로 종료되고, 기존에 실행 중이던 PRIVON(트레이 아이콘, 클립보드 보호)은
그대로 계속 동작합니다.

---

## 베타 상태 및 피드백

PRIVON은 실사용 환경에서의 검증을 위한 **공개 베타**입니다. 아직 1.0 수준의
안정성을 보장하지 않으며, 예상하지 못한 동작이 발견될 수 있습니다. 문제를 발견하시면 GitHub
Issue 또는 Discussions 탭으로 알려주세요.

---

## 소스에서 직접 빌드하기

> 아래는 일반 사용자를 위한 절차가 아닙니다. 직접 빌드하려는 개발자를 위한 절차입니다.

### 요구 사항

- Windows 11 x64 (v0.4.4-beta의 QA 예정 대상이며, 이전 릴리스는 Windows 10/11로
  기록되었습니다)
- .NET 10 SDK

### 복원 / 빌드 / 테스트

```powershell
dotnet restore PRIVON.slnx
dotnet build PRIVON.slnx -c Release
dotnet test PRIVON.slnx -c Release
```

### 일반 개발자용 게시(publish)

```powershell
dotnet publish src/Privon.App/Privon.App.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:PublishReadyToRun=false `
  -p:DebugType=None `
  -o publish/win-x64
```

self-contained win-x64 빌드를 만듭니다 — 최종 사용자가 .NET 런타임을 별도로 설치할 필요가
없습니다. 이는 아래의 인증된(certified) 릴리스 패키징과는 별개인, 일반 로컬 개발자용
publish입니다 — clean-source 검사도, provenance 검증도 수행하지 않으며 ZIP/체크섬도
생성하지 않습니다.

### 인증된(certified) 릴리스 패키징

`tools/publish-release.ps1`은 강화된(hardened) 인증 릴리스 패키징 경로입니다: working
tree가 clean한지 검사하고, 정확한 Git commit에 고정된 격리된 detached worktree에서만
빌드하며, 빌드된 실행 파일이 요청한 버전과 해당 commit의 SHA를 실제로 모두 담고 있는지
검증하고, 금지된 산출물(테스트 바이너리, PDB, 로컬 사용자 데이터 파일)을 스캔한 뒤에야
ZIP + SHA-256 체크섬을 생성합니다. `-Version`은 필수이며 기본값이 없습니다.

```powershell
.\tools\publish-release.ps1 -Version "0.4.4-beta"
```

(위 명령은 호출 형태를 보여줍니다. 공개된 v0.4.4-beta 패키지는 이 방법으로 만들었습니다([공개 기록](#공개-기록) 참고). 이 스크립트는
ZIP과 SHA-256 체크섬만 만들며 코드서명은 하지 않고, 이 릴리스 계열에는 자동 업데이트가 없습니다.)

---

## 검증 현황

- PRIVON의 release gate는 릴리스 후보를 패키징하기 전에 전체 자동화 테스트
  스위트(Core/Detection/Windows/Storage/App)에 실패가 없고, 배포되는 제품 프로젝트가
  빌드 경고 0개·오류 0개일 것을 요구합니다. 솔루션 빌드는 테스트 프로젝트도 함께
  컴파일하며, 현재 테스트 코드에서 분석기 경고 15개(xUnit 사용 규칙과 nullable 주석 경고 1개)가
  보고됩니다. 이는 배포 제품에 포함되지 않습니다. GitHub Actions는 `main`으로 가는 모든
  pull request에서 제품 빌드, 순수 관리 코드 단위 테스트, 브라우저 확장 프로그램 테스트를
  실행하며(필수 검사) CodeQL도 함께 돕니다. 실제 클립보드·DPAPI·레지스트리·네이티브 훅을
  쓰는 테스트는 수동 일회용 runner나 격리 QA 계정에서만 실행합니다
  ([docs/qa-environment.md](docs/qa-environment.md)). CI 통과는 보안 검증이 아닙니다.
  (정확하고 날짜가 명시된 통과 개수는 이 상시 문서가 아니라 릴리스 증거/릴리스 노트에 남깁니다.)
- 실제 Windows 클립보드를 대상으로 한 320회 실측 시도: 낮음/중간 위험도 개인정보는 보호가
  필요한 모든 경우에 자동으로 보호·검증되었고, 높은 위험도(NeedsDecision) 값은 자동으로
  조용히 보호되지 않고 사용자 확인을 위해 그대로 남겨짐이 정상적으로 확인됨(이 측정은 위의
  0.4.1 개정 이전의 것이며, 개정 후에는 Level 3 값도 곧바로 보호됩니다)
- 실제 Windows + 실제 ChatGPT Windows Desktop 환경에서의 클립보드 보호 동작 확인(smoke
  test) 통과 — 다른 애플리케이션에서 먼저 복사한 뒤 ChatGPT로 전환하는 경우 포함
- 과거 데스크톱 smoke test에서 지원되지 않는 애플리케이션에 개입하지 않음을 확인했습니다.
  Chrome 웹 지원은 별도의 확장 프로그램 및 권한 부여 테스트로 검증합니다.
- Windows 세션 잠금(Win+L) 관련 동작 확인(smoke test) 통과
- 선택적 자동 시작 기능을 실제 Windows 재부팅/로그인으로 켠 상태·끈 상태 양쪽 모두 확인
  통과
- PRIVON이 이미 실행 중일 때 다시 실행해도 중복 인스턴스가 생기지 않음을 확인 통과
- Release용 publish 산출물 실행 확인(smoke test) 통과

이 검증은 테스트된 범위와 조건 안에서의 결과이며, "모든 환경에서 완벽하게 동작함"을
의미하지 않습니다.

> **v0.4.4-beta(인도 팩, 이메일 겹침 처리, 밀집 입력 시간 수정) 검증 현황: 부분 완료 — pre-release로 공개되었으며 release gate는 완료되지 않았습니다.**
> 공개된 커밋은 `56218b660756f15c2c29545d064130f19f902e7c`이며, `src`·`tests`·`extension` 트리는 QA 후보 `b2e33dc5248f62cebec822231b44181ee12d43cb`와
> 같습니다(README와 문서 네 개만 다릅니다). pull request head에 대해 빌드, 안전 테스트, CodeQL, 관리형 테스트가 GitHub Actions(일회용
> runner, 실패 0)에서 통과했고, 격리 QA 계정에서 전체 자동 테스트를 두 번(후보 `in4`·`in5`: 7,830건·7,865건, 실패 0) 실행했습니다. 실제 기기에서는 합성 값과
> ChatGPT 데스크톱 경로로 인도 41건 중 41건, 이메일 설정 켬·끔 이메일 사례 16건 중 16건, 40만 자 연쇄 입력(1.6초에 치환, 다음 복사 22 ms에 보호)이
> 기대대로 동작했습니다. **검증하지 못한 것:** 실제 기기에서 처리 중 종료(227 ms는 처리가 끝난 뒤 잰 값입니다), ChatGPT 입력창의 매우 긴 붙여넣기(막힘),
> Chrome 웹 경로, 비패키지 Claude Desktop, CPU·메모리 사용량, 라벨 없는 그룹 Aadhaar의 실제 사용 비율. QA 계정은 Controller의 답변을 근거로 전용 테스트
> 계정으로 취급했으며 화면으로 확인하지는 못했습니다. 국가 설정을 바꾼 직후나 재시작 직후 첫 보호는 QA에서 최대 2.6초 걸렸습니다(조사 중).
> **이 릴리스에서 고친 기존 결함:** 한 번의 복사에 탐지된 값이 매우 많으면(예: 이메일 주소 40만 자) 스캔이 17초(국가 팩을 켜면 34초) 걸리고 종료가 제한
> 시간에 실패했습니다. **v0.4.3-beta 이하에도 이 결함이 있습니다.** O-3는 열려 있으며 인도의 민감도 최상위 값에도 적용됩니다. 알려진 한계: 미국·영국 팩은 이메일
> 주소와 겹치는 값을 주소 전체로 넓히지 않고, 두 나라의 주소 값이 하나의 이메일 모양 텍스트에 이어 붙으면 호스트 조각이 남을 수 있습니다([release-gate.md](docs/release-gate.md) 참고).
> 공개된 ZIP 자체는 실제 기기에서 실행하지 않았습니다(구성·해시·버전 표기는 검증). 이메일 주소와 겹치는 값에 대한 브라질 팩의 처리는 v0.4.3-beta와 다릅니다.

> **v0.4.3-beta(브라질 팩과 이메일 검사 시간 수정) 검증 현황: 부분 완료 — pre-release로 공개되었으며 release gate는 완료되지 않았습니다.**
> 공개된 커밋은 `0feff91cd8747cc85ecd16870e5d1201d46d46ee`이며, 제품 소스는 QA 후보 `137581462265776f60f30f94cdc7a27ca20d4b8c`와
> 같습니다(README와 문서 두 개만 다릅니다). 그 후보에 대해 빌드, 안전 테스트, CodeQL, 관리형 테스트가 GitHub Actions(일회용
> runner, 실패 0)에서 통과했고, 격리 QA 계정에서 전체 자동 테스트(7,280건, 실패 0)를 실행했습니다. 실제 기기에서는 합성 값과
> ChatGPT 데스크톱 경로로 브라질 30건 중 30건, 이메일 4건 중 4건이 기대대로 동작했고, 브라질의 기본 꺼짐, 네 국가 팩 동시
> 켜짐, 재시작, 손상된 활성화 기록, v0.4.2-beta와의 저장소 공유, 원문 없는 진단 로그도 확인했습니다. **검증하지 못한 것:** 실제
> 기기에서 매우 긴 글을 붙여넣는 경우(ChatGPT 입력창이 긴 붙여넣기를 첨부파일로 바꿔 그 시험이 막혔습니다), Chrome 웹 경로,
> 비패키지 Claude Desktop, CPU·메모리 사용량, 라벨 없는 CPF의 실제 사용 오탐률. 국가 설정을 바꾼 직후나 재시작 직후 첫 보호는 QA에서
> 0.5~1.3초 걸렸습니다. **이 릴리스에서 고친 기존 결함:** 공백 없이 이어진 긴 글에서 이메일 탐지기의 시간이 길이의 제곱으로
> 늘어(2만 자에 약 12초) 다음 복사의 보호가 늦어졌습니다. **v0.4.2-beta에도 이 결함이 있습니다.** O-3는 열려 있으며 브라질의 민감도
> 최상위 값에도 적용됩니다. 공개된 ZIP 자체는 실제 기기에서 실행하지 않았습니다(구성·해시·버전 표기는 검증). 한국·Global·미국·일본·영국 값의 탐지 규칙은
> 그대로이나 Global 이메일 탐지가 쓰는 공통 이메일 매칭 엔진은 바뀌었습니다. [release-gate.md](docs/release-gate.md)를 참고하세요.

> **v0.4.2-beta 검증 현황: 부분 완료 — pre-release로 공개되었으며 release gate는 완료되지 않았습니다.** 공개된 제품 코드에 대해 빌드, 안전 단위
> 테스트, 확장 프로그램 테스트가 GitHub Actions에서 통과했고, 관리형 통합 테스트는 일회용 runner와 격리 Windows QA
> 계정에서 실패 0으로 실행되었습니다(Windows 테스트 1개 건너뜀). 실제 기기에서는 합성 값과 ChatGPT 데스크톱 경로로
> 영국 탐지의 기본 꺼짐과 켜짐, 세 국가 팩의 독립성, 재시작 유지, 손상된 활성화 기록, 0.4.1 후보 빌드와의 저장소 공유,
> 원문 없는 진단 로그를 관찰했습니다. 그 뒤 영국 전화번호 탐지기를 수정했고, 최종 후보에서 그 테스트와 영향받는 전화번호 사례를
다시 실행했으며 필수 검사는 모두 통과했습니다. **검증하지 못한 것:** Chrome 웹 경로와 비패키지 Claude Desktop(영국 값이든 그 밖의
> 값이든), 영국 탐지를 끈 뒤의 트레이 줄, 이번 버전의 CPU·메모리 사용량, 공개된 릴리스 ZIP 자체(구성과 버전 표기는 검증했으나 실제 기기에서 실행하지 않았습니다). 아래의 O-3는 열려 있으며
> 영국의 민감도 최상위 값에도 적용됩니다. [release-gate.md](docs/release-gate.md)를 참고하세요.

> **v0.4.1-beta 검증 현황: 부분 완료 — 릴리스 승인이 아닙니다.** 위에 적힌 결과는 이전 릴리스
> 계열 또는 개정에서 얻은 것입니다. v0.4.1-beta 후보 자체에 대해서는 제품 빌드와 안전 단위
> 테스트가 GitHub Actions에서 통과했고, 일회용 runner와 격리 Windows QA 계정에서 관리형
> 통합 테스트가 실패 0으로 통과했으며, 클립보드 보호·결정창·세션 잠금·정상 종료를 합성 데이터로
> 실제 기기에서 관찰했습니다. 설치·업그레이드·복구·성능 결과는 같은 제품 코드의 직전 QA
> 라운드 값입니다(설정 창 표시 파일 하나만 다릅니다). **검증하지 못한 것:** 실제 브라우저에서의 Chrome 웹 경로와
> 지원되는(비패키지) Claude Desktop 설치. **설명되지 않은 것:** 이전 QA에서 Protect All을 눌렀을 때
> 무관한 이전 보호 문장이 클립보드에 남은 현상이 두 번 있었습니다. 클립보드를 직접 쓰는 QA
> 도구가 같은 모양의 변화를 재현했고 PRIVON 자신의 쓰기는 모두 설명되었으나, 이전 현상의 원인은
> 확정되지 않았습니다. **열린 한계(O-3):** 다른 프로그램이 클립보드를 약 0.9초 이상 점유하면
> 원문이 남고 확인창이 뜨지 않을 수 있습니다. release gate는 아직 완료되지 않았습니다. 승인된 v0.4.1-beta 범위는 clipboard-first 및 수동
> 붙여넣기·전송이며, Verified는 clipboard 쓰기·read-back만 의미합니다. composer 검증이나 전송 차단을
> 보장하지 않습니다. 지원 대상 확인, 필수 개인정보 보호, 지원 corpus, 오래된 결과 거부, 원문 로그
> 금지, 성능, 세션 정리, 손상된 저장소 검증은 그대로 필요합니다. 자동 업데이트 관련 조건은 실제
> 산출물에 해당 기능이 없음을 확인한 후에만 적용 제외할 수 있으며, 수동 배포 무결성·설치·업그레이드·
> 복구 검증은 유지합니다. 미해결 위험은 OPEN입니다. [release-gate.md](docs/release-gate.md) 참고.
> 이 문서의 어떤 내용도 릴리스 승인이 아닙니다.

---

## 공개 기록

**v0.1.0-beta** — 최초 공개 Release

- 공개일: 2026년 8월 22일
- 최초 공개 소스 commit: `98a5c2d`
- tag 대상 commit: `1380d44`
- 배포 ZIP SHA-256: `d1417848847f5f2140bbf619662973ef69c86dff65ecd45607db8acf7699281f`

**v0.2.0-beta**

- Tag 생성일: 2026년 8월 23일
- tag 대상 commit: `358c990`

**v0.2.1**

- 이전 후보 기록으로 보존합니다.

**v0.3.2-beta**

- GitHub Releases에 2026년 9월 14일 공개되었습니다(pre-release).
- tag 대상 commit: `a575b49`
- Chrome Web Store 0.3.2 패키지는 자동 게시를 끈 상태로 심사 제출되었습니다.
- 제출 패키지의 정확한 provenance는
  [`docs/release-0.3.2-store-provenance.md`](./docs/release-0.3.2-store-provenance.md)에 기록합니다.

**v0.4.0-beta**

- 2026년 11월 5일(KST) GitHub Releases에 pre-release로 공개되었습니다.
- tag 대상 commit: `10ecd36`
- 릴리스 ZIP `PRIVON-0.4.0-beta-win-x64.zip`(69,607,912 bytes) SHA-256:
  `3a1aab4b6a751da5bad9f73133c63614158fa44091f688f3d0da83675507bfb3`
- 이 릴리스는 전체 release gate 통과로 표시되지 않았습니다.
<!-- PROVENANCE_CHECKED 2026-12-09: 위 v0.4.0-beta 값은 공개 GitHub Release(게시일, prerelease, 대상 main), 주석 tag(commit 10ecd36을 가리킴), 릴리스 ZIP 자산(이름, 69,607,912 바이트, SHA-256 digest 3a1aab4b...bfb3)과 대조했습니다. 별도 .sha256 자산의 내용은 다시 읽지 않았습니다. -->

**v0.4.1-beta**

- 2026년 12월 11일(KST) GitHub Releases에 pre-release로 공개되었습니다(2026-12-10T15:07:42Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.1-beta>
- tag 대상 commit: `4328c45a6bff8f6024280156175724e1f35a9642` (`main` commit)
- 릴리스 ZIP `PRIVON-0.4.1-beta-win-x64.zip`(69,682,244 bytes) SHA-256:
  `77fa74ab409ff0fb285eb25e9e4fcbde8697cf49c19b190f0c4879a87daa0a94`
- 이 릴리스는 전체 release gate 통과로 표시되지 않았습니다. release gate는 완료되지 않았으며, 열린 항목과
  검증하지 못한 항목(실제 기기에서 검증하지 못한 Chrome 웹 경로와 비패키지 Claude Desktop 포함)은 릴리스 노트와
  [docs/release-gate.md](docs/release-gate.md)에 적혀 있습니다.
<!-- PROVENANCE_CHECKED 2026-12-11: 위 v0.4.1-beta 값은 공개 GitHub Release(게시 시각, prerelease, 대상 main), tag(commit 4328c45), 릴리스 ZIP을 새로 내려받은 값(69,682,244 바이트, SHA-256 77fa74ab...0a94)을 .sha256 자산 내용과 대조했습니다. -->

**v0.4.2-beta**

- 2026년 12월 15일(KST) GitHub Releases에 pre-release로 공개되었습니다(2026-12-15T00:42:00Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.2-beta>
- tag 대상 commit: `7a75ffaa969b561f16b78cc8d5f5dd4df6cc1052` (`main` commit)
- 릴리스 ZIP `PRIVON-0.4.2-beta-win-x64.zip`(69,699,545 bytes) SHA-256:
  `2d810f190206d601b65b072d5b58c4bf60c9ba10630d2cf7728353358667bf60`
- 이 릴리스는 전체 release gate 통과로 표시되지 않았습니다. 열린 항목과 검증하지 못한 항목(실제 기기에서 검증하지 못한 Chrome 웹 경로와
  비패키지 Claude Desktop 포함)은 릴리스 노트와 [docs/release-gate.md](docs/release-gate.md)에 적혀 있습니다.
<!-- PROVENANCE_CHECKED 2026-12-15: 위 v0.4.2-beta 값은 공개 GitHub Release(게시 시각, prerelease), tag(commit 7a75ffa), 릴리스 ZIP을 새로 내려받은 값(69,699,545 바이트, SHA-256 2d810f19...bf60)을 .sha256 자산 내용과 대조했습니다. -->

**v0.4.3-beta**

- 2026년 12월 16일(KST) GitHub Releases에 pre-release로 공개되었습니다(2026-12-16T07:47:19Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.3-beta>
- tag 대상 commit: `0feff91cd8747cc85ecd16870e5d1201d46d46ee` (`main` commit)
- 릴리스 ZIP `PRIVON-0.4.3-beta-win-x64.zip`(69,722,724 bytes) SHA-256:
  `a64d0ff51751539392a1106fcbe70a25347347fca1939aedd4b16e3d8ff1102b`
- 이 릴리스는 전체 release gate 통과로 표시되지 않았습니다. 열린 항목과 검증하지 못한 항목(실제 기기에서 검증하지 못한 Chrome 웹 경로와
  비패키지 Claude Desktop, 실제 기기의 긴 붙여넣기 포함)은 릴리스 노트와 [docs/release-gate.md](docs/release-gate.md)에 적혀 있습니다.
<!-- PROVENANCE_CHECKED 2026-12-16: 위 v0.4.3-beta 값은 공개 GitHub Release(게시 시각, prerelease), tag(commit 0feff91), 릴리스 ZIP을 새로 내려받은 값(69,722,724 바이트, SHA-256 a64d0ff5...102b)을 .sha256 자산 내용과 대조했습니다. -->

**v0.4.4-beta**

- 2026년 12월 17일(KST) GitHub Releases에 pre-release로 공개되었습니다(2026-12-17T06:20:59Z):
  <https://github.com/kr-dwarf/PRIVON/releases/tag/v0.4.4-beta>
- tag 대상 commit: `56218b660756f15c2c29545d064130f19f902e7c` (`main` commit)
- 릴리스 ZIP `PRIVON-0.4.4-beta-win-x64.zip`(69,762,986 bytes) SHA-256:
  `78ca70cf504a2b5214e613f16c2962515e00443f3aa2c1fe14134c8a2c7b0e42`
- 이 릴리스는 전체 release gate 통과로 표시되지 않았습니다. 열린 항목과 검증하지 못한 항목(실제 기기의 처리 중 종료, 실제 기기에서 검증하지 못한 Chrome 웹 경로와
  비패키지 Claude Desktop 포함)은 릴리스 노트와 [docs/release-gate.md](docs/release-gate.md)에 적혀 있습니다.
<!-- PROVENANCE_CHECKED 2026-12-17: 위 v0.4.4-beta 값은 공개 GitHub Release(게시 시각, prerelease), tag(commit 56218b6), 릴리스 ZIP을 새로 내려받은 값(69,762,986 바이트, SHA-256 78ca70cf...0e42)을 .sha256 자산 내용과 대조했습니다. -->

---

## 문서와 릴리스

- [GitHub Releases](https://github.com/kr-dwarf/PRIVON/releases) — 공개된 버전, ZIP, SHA-256 체크섬
- [Release gate](docs/release-gate.md) — 검증된 것과 아닌 것, 열린 위험
- [Threat model](docs/threat-model.md) · [Architecture](docs/architecture.md) · [Japan pack](docs/japan-pack.md) · [UK pack](docs/uk-pack.md) · [Brazil pack](docs/br-pack.md) · [India pack](docs/in-pack.md) · [Canada pack (0.4.5 후보, 미공개)](docs/ca-pack.md)
- [GitHub 릴리스 매뉴얼](docs/github-release-manual.md) — 버전을 만들고 검증하고 공개하는 절차
- [QA 환경](docs/qa-environment.md) — 실기기 QA를 안전하게 수행하는 방법
- [기여 안내](CONTRIBUTING.md) · [보안 정책](SECURITY.md)

---

## 라이선스

PRIVON 소스 코드는 GitHub에서 공개적으로 열람할 수 있으며, **PolyForm Shield 1.0.0**
라이선스로 배포됩니다.

- 이는 OSI(Open Source Initiative) 공인 오픈소스 라이선스가 아니라 **소스공개형
  (source-available)** 라이선스입니다. "오픈소스"라는 표현은 정확하지 않습니다.
- 일반적인 사용, 소스 코드 열람, 수정, 그리고 GitHub 상의 협업(포크, Pull Request 등)은
  라이선스가 허용하는 범위 안에서 가능합니다.
- 다만 PRIVON을 이용해 PRIVON(또는 라이선서가 PRIVON을 이용해 제공하는 다른 제품)과
  **경쟁하는 제품이나 서비스를 제공하는 행위**는 라이선스에 의해 제한됩니다.
- **Microsoft 구성요소 약관은 내려받기 전에 확인할 수 있습니다.** 아래 링크와 릴리스 노트에 같은 링크가 있습니다:
  [Windows용 .NET 라이선스 정보](https://github.com/dotnet/core/blob/main/license-information-windows.md),
  [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm),
  [Windows SDK License](https://learn.microsoft.com/legal/windows-sdk/license), PRIVON의 대응표
  [`third-party/dotnet/MICROSOFT-COMPONENTS.txt`](third-party/dotnet/MICROSOFT-COMPONENTS.txt). Microsoft 구성요소에 대한 이 약관에
  동의하지 않으면 릴리스 ZIP을 내려받거나 사용하지 마세요.
- 릴리스 ZIP에는 자체 조건을 가진 Microsoft 구성요소(.NET 런타임, WPF 네이티브 라이브러리)도 들어 있습니다(.NET Library License,
  Windows SDK License, MIT). ZIP의 `licenses\` 폴더에 해당 조항과 대응표가 있으며, 해당 구성요소에 대해서는 그 조항을 지키는 것도
  PRIVON 사용에 포함됩니다(`licenses\MICROSOFT-COMPONENTS.txt` 참고).
- 정확하고 구속력 있는 전체 조항은 반드시 저장소 루트의 [`LICENSE`](./LICENSE) 파일을
  확인해 주세요. 이 설명은 요약일 뿐이며, 실제 권리·의무는 `LICENSE` 원문이 우선합니다.
