# PRIVON 0.6.1 (WP B) — 착수 기준선과 범위

> 2026-12-30 Controller 지시에 따라 [0.6 확정 계획](privon-0.6-final.md) §4를 0.6.0 마감 시점의 실제 코드·증거에 대조해 고정한다.
> **이 문서는 착수 승인이 아니다.** 구현 착수, 병합, Draft, 공개, 확장 게시, 저장소 규칙 변경은 각각 별도 승인이다.
> 이 문서와 확정 계획이 다르면 확정 계획이 우선한다.

## 1. 착수 기준선

| 항목 | 값 |
|---|---|
| 브랜치 | `main`(이 문서를 병합한 commit) |
| 제품 코드 | `22fe314`(PR #46)과 같다. 그 뒤의 `main` 변경은 문서뿐이며 `src/`·`tests/` 차이 0 |
| 공개 버전 | `v0.6.0-beta` pre-release, tag → `3b663c3`, ZIP SHA-256 `72d61443d7de8f09cd935b77a1c9dcaf718af89ba07ca62697c69caa41f5a9f1` |
| 확장 | 스토어 게시 0.3.2. `extension-0.3`(0.3.3)과 `extension`(0.5.1)은 미게시 |
| 자동 시험(`42600f3`, main CI) | T0 4,357(10개 프로젝트, 실패·skip 0) / T1 App 3,116, Storage 147, Japan 480, U.S. 1,149 |
| 브랜치 계획 | `feat/0.6.1-architecture-usability` 1개, Draft PR 1개 |

착수할 때 `HEAD`·clean·origin을 다시 확인한다.

## 2. 범위

순서대로 한 통합 WP로 진행한다. 단계마다 따로 승인받지 않는다.

| ID | 내용 | 0.6.0 마감 시점의 사실 | 끝났다는 증거 |
|---|---|---|---|
| B1 | CI·적합성 | 실기기 계열은 `native-tier.yml`이 PR에서 일회용 러너 3회로 돈다(필수 아님). T1 필수 승격 조건은 [release-gate](../release-gate.md)의 2026-12-30 대조 참조 | 간헐 실패 2건(§3)의 원인 판정과 수정, 출고 실행 파일로 하는 훅 적합성 시험(가능한 범위) |
| B2 | 쓰지 않는 코드 정리, 국가 팩 공통화 | 입력창 읽기: `ComposerTextReader`는 시작되지만 `ClipboardComposerVerifier.VerifyAsync`를 부르는 곳이 `src/`에 없다. 공통화 대상은 UK·BR·IN·CA·AU 5개 팩(JP·US는 고유 계약 유지) | 제거 전 참조·책임·계약 확인 기록. **동작 변화 0**: 0.6.0과 합성 입력 차등 비교 차이 0(의도한 제외 0), 이전 설정 파일을 그대로 읽음, 손상 격리·rollback |
| B3 | 메모리·성능 | 0.6.0의 §15 #10은 `NOT_RUN`(실기기 측정 전) | 꺼진 팩 초기화 제거와 입력창 스레드 제거 전후를 같은 전원·조건에서 0.6.0·공개판과 비교. G2 목표(유휴 CPU 0.5%, 메모리 100MB, 지속 150MB 조사 기준)는 비차단. 성능 때문에 보호를 약화하지 않는다 |
| B4 | 탐지: 라벨 붙은 한국어 이름·주소, 겹치는 전화번호·이메일, soft hyphen·word joiner | 탐지 규칙은 0.6.0에서 바꾸지 않았다 | 구현 전에 기대값 고정 → RED → GREEN. 오탐·미탐·교차팩 시험. **B2와 commit을 섞지 않는다**(B4만 되돌릴 수 있어야 한다). 새 보호 정책 변경은 별도 결정 |
| B5 | 설정 네 묶음(보호/수명/연결/언어·기타), 트레이 간결화, 한·영 문구, 확장의 작은 오류 | 결정 창이 "남아 있는 것과 수명" 창의 "세션 값 지금 지우기" 단추를 대부분 가린다(060co4, `OPEN`) | 가림 해소, 기존 설정 값·보안 기본값 불변, 화면 확인 |
| B6 | GitHub Actions 패키징 비교, 배포 provenance | 0.6.0 ZIP은 로컬 `tools/publish-release.ps1`로만 만들었다 | 파일별 차이 목록. 서명·자동 업데이트·설치·배포 실행은 하지 않는다 |
| B7 | 문서 현행화(구조·로드맵·README·계약 표), Chrome 웹 5개 경로, CLI Edit·NotebookEdit·PowerShell·첨부 적합성 | Chrome 웹 G3 `NOT_RUN`, 실계정 H5 `NOT_RUN` | 경로마다 PASS 또는 지원 표시 내림·`NOT_RUN`. 새 로그인·실제 전송 금지. Dependabot·의존성의 근거와 처분 |

## 3. 0.6.0에서 넘어온 항목

- **결정 창의 단추 가림** — B5.
- **T1 간헐 실패 2건(2026-12-24, 원인 미판정)** — B1.
  - `LongInputCoordinatorTests.ExitAskedForDuringADenseGluedInputScan_StillCompletesWithinTheWorkerStopTimeout`: worker 종료 대기 5초 초과 1회. 다음 성공까지 .NET 코드 변경 없음. 시험 문제인지 종료 지연(제품)인지 먼저 판정한다.
  - `SingleInstanceGuardTests.TryAcquire_AfterAbandonment_StillSucceeds_NoPermanentLockout`: 실패 1회, 다음 실행에서 무관한 변경만으로 통과.
- **유지(`OPEN`/`HOLD`/`NOT_RUN`)**: O-3, W1b, T69-A, A2, R-1, retained handles, Protect All 과거 원인 `UNKNOWN`, A-1, MIT/USPS/NANPA, d3b, `PRIVON_BACKUP_20261105`, Dependabot #13·#14, §15 #11의 `NOT_RUN` 항목, 클립보드 원문 자동 치환·삭제와 Win+V 자동 삭제(`HOLD`), Windows 10(지원 범위 밖). 관련 G1 결함이 실제로 확인되면 이월하지 않는다.
- **QA 도구**: 툴팁 메뉴 판정(OPEN-1), 화면 밖 메모장 탭(OPEN-2). 도구 문제이며 제품 결함과 구분한다.

## 4. 제외

0.7 이미지·OCR·PDF·Office, 0.8 서명·자동 설치·업데이트, 0.9 기타 하드닝, 새 국가, CLI/MCP 확대, 가상 폴더·지연 렌더링 출시, 전역 감시, 프로세스 주입, 네트워크 가로채기, 문장 전체 모델 도입, 일괄 리라이트, 지원 경로의 자동 확대.

## 5. 검증과 완료

- RED → 최소 변경 → GREEN. 개발 계정은 T0만, T1은 CI·격리 QA, T2·T3은 QA 계정 또는 일회용 러너.
- 최종 head의 CI·CodeQL·T1·실기기 계열 결과, 실패·skip·실행 건수 보존. 독립 검토 BLOCKING·IMPORTANT 처분.
- 실기기 QA는 한 번에 묶는다: 시작·첫 보호(B2·B3), 팩 켜기·끄기(B2), 새 탐지 값(B4), 설정·트레이 화면(B5), 지원 경로(B7). 무관한 기존 PASS는 승계한다.
- G1(허위 성공, 데이터 손상, 핵심 장애, 원문 노출, 배포 무결성)은 차단.
- STOP: 승인 범위 밖 보안·제품 계약, 신규 권한·의존성·외부 통신, 실개인정보·키 노출, 파괴적 손실, G1.

## 6. 별도 승인이 필요한 것

착수, 병합, Draft, 공개, 스토어 게시(0.3.3·0.5.1), 공개 릴리스 노트 정정, 저장소 ruleset(T1 필수 지정), 라이선스.
