# QA 지시서 형식

개발 계정이 QA 계정에 넘기는 지시서의 뼈대다. 절차와 안전 요건은 [qa-environment.md](qa-environment.md)가 정하며 여기에 다시 쓰지 않는다. 지시서는 `tools/qa-stage.ps1 -Handoff`로 후보와 함께 반출한다.

`<…>`를 채우고 해당 없는 절은 "해당 없음"이라고 적는다. 개인 경로·계정 정보·실제 개인정보는 쓰지 않는다. 합성 문장만 쓴다.

```markdown
# PRIVON <버전> <후보 이름> 격리 QA

## 대상
- 후보: <ZIP 이름>, SHA-256 <해시>, ProductVersion <값>, 소스 commit <SHA>
- 비교용(성능 측정이 있을 때): <공개 ZIP 이름과 SHA-256>

## 전달 파일
INPUT: <기대값 파일>
INPUT: <복사할 문장 파일>

## 범위와 하지 않는 것
- 확인한다: <항목>
- 반복하지 않는다: <이전 후보에서 확인했고 이번 변경이 건드리지 않는 항목>
- 제품 수정·병합·공개 없음. 기대와 다른 결과는 그대로 기록한다.

## 시작 전
- 계정: 대상 앱은 개인정보 없는 전용 시험 계정이거나 로그아웃 상태(로그인 창)여야 한다(qa-environment.md §4-1). 아니면 그 항목은 BLOCKED. QA AI가 쓰는 계정의 종류도 결과에 적는다
- `qa-env-check.ps1 -VerifyView` 종료 코드 0 확인(qa-environment.md §1-1). 아니면 중단
- 자동 조작이면: 조작 스크립트는 `in\tools\qa-ui.ps1`의 함수만 쓰고, 시작 전에 `in\tools\qa-ui-probe.ps1`이 `GUARD: PASS`여야 한다. 회차는 `Invoke-QaStep`으로 감싸 이어 할 수 있게 한다. 트레이 메뉴는 `New-QaMenuTarget`, 메모장 파일은 `New-QaNoteFile`·닫기는 `Close-QaNoteTab`, 판정 불일치는 `Assert-Qa`로 던진다(qa-environment.md §7-1·§7-2)
- 결과에는 각 항목의 **최초 결과와 재시험 결과**를 함께 적고, 무효 시도(`invalid`)·창 없음(`absent`)·도구·스크립트 오류(`error`)를 판정 불일치(`failed`)와 구분하고, 앞의 셋은 원인을 확인하기 전에는 제품 결함에서 제외하지 않는다
- BASELINE(채팅으로 받은 값) 대조, C1–C9 현재 확인, 실제 저장소 이름 변경 보존, Run 키 기록 (qa-environment.md §3–§6)

## 구성과 확인 항목
| 구성 이름(cfg) | 켤 팩 | 이메일(mail) |
|---|---|---|

| 번호 | 복사할 문장(합성) | 구성 | 기대 |
|---|---|---|---|

기대값의 출처: <실제 처리기 / 테스트 파이프라인 후보 범위 / 추정> — 출처가 다르면 항목별로 적는다.

## 성능 (있을 때)
<조건, 반복 횟수, 비교 대상, 기록할 값. 판정 아님을 명시>

## 알려진 한계
<이번에 기대하지 않는 동작>

## 보고
`out\RESULT-<이름>.md`, `out\evidence\`(사례 줄 형식과 MANIFEST는 qa-environment.md §9).
실행하지 않은 항목은 NOT_RUN으로 적는다.
```
