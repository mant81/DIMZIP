# DIMZIP 하네스 분석 및 스킬 문서화

일자: 2026-11-17. 기준: D:/ai/my_harness/skills/myharness/SKILL.md, 팩토리 1.9.2. [프로젝트 목차](README.md) · [스킬 사본](skills/README.md).

## 분석

팩토리 Phase 0의 기존 구성 감사와 운영·유지보수 경로를 적용했다. 새 하네스 생성 대신 기존 자산을 재사용했다. dimzip-dev가 생성·검증 흐름을 조율하고 빌더와 리뷰어가 WPF·아카이브 안전성·QA 스킬을 공유한다. Claude 스킬과 Codex 스킬은 별도 실행 경로로 유지되고 Codex 역할 정의는 .codex/agents에 있다.

스킬 4개의 역할은 화면·I/O·검증·통합으로 나뉜다. 압축 무결성 우선, 전체 재해제와 SHA-256·파일/폴더 목록 비교, 실패·취소 시 원본 보존 및 ZIP 백업 유지 정책은 기존 아카이브 안전성 스킬에 명시되어 있다. 이번 문서 작업은 제품의 무결성 보장을 새로 입증하지 않는다.

## 발견 및 처리

| 발견 | 처리 |
|---|---|
| 상위 문서명이 DIMPIK | DIMZIP으로 수정 |
| 00_project~10_test 분류 README 모두 부재 | 분류 README 생성, 현존 문서로 연결 |
| PRODUCT_SPEC.md 부재 | 실제 최종 PRD·화면 명세·PNG로 연결 |
| 스킬 사본 부재 | 00_project/skills에 전체 폴더 복사, SHA-256 목록 작성 |
| dimzip-dev의 scripts/harness-intake.mjs 명령 경로 부재 | 원문 보존, 실제 .agents/skills/dimzip-dev/scripts/harness-intake.mjs로 결선 검사 수행 |
| 스킬의 DIMZ·7Z 미정 표현과 후속 형식 구현 기록 사이 시점 차이 | 사본 원문 보존, 현재 지원 범위는 최신 구현 기록과 소스 확인 필요 |

스킬 내부 지침을 변경하지 않고 문서 사본으로 보존했다. 기존 명세와 작업 결과서는 경로를 보존해 새 분류 목차에 연결했다. API·연계의 별도 명세는 아직 없음을 명시했다.

## 실제 실행 근거

- 팩토리 harness-intake.mjs scan: 두 런타임에서 스킬 4개와 빌더·리뷰어 탐지. AGENTS_DUPLICATE, LINKS_INVALID, UNKNOWN_FIELDS 모두 none.
- 실제 원본 경로의 harness-intake.mjs verify --orchestrator dimzip-dev: completion/tier/approval/assets/premise.claude/premise.agents 모두 ok.
- 프로파일: DECLARED none, ASSUMED completion irreversible cost approval assets egress. 최초 생성 당시 가정을 사용자 확정값으로 바꾸지 않았다.
- check-review-tools.sh codex: AVAILABLE codex, REVIEWERS none, SHADOWED none. 외부 독립 리뷰는 수행하지 않았다.
- 최초 스킬 본문의 잘못된 결선 명령은 MODULE_NOT_FOUND로 실패했고, 위 실제 경로로 재실행해 성공했다.
- 복사 시 숨김 파일을 포함하고 원본·사본 SHA-256과 파일 목록을 대조한다. 기존 validate-harness.mjs는 사본 references/behavior-specs.md의 정규식 예제를 링크로 오인하여 실패했다. 검사 스크립트는 수정하지 않았다. 코드 블록·인라인 코드를 제외한 별도 Node 검사로 문서 상대 링크 93개를 확인했고, Codex·Claude·문서 사본 세 트리 각각 16개 파일의 목록·내용 및 COPY_MANIFEST.json의 SHA-256 대조를 모두 통과했다.

제품 코드·압축 I/O 변경이 없는 문서 작업으로 앱 빌드·아카이브 회귀 검사는 수행하지 않는다. 하드웨어 장애를 포함한 무오류를 주장하지 않는다.
## 후속 문서 이동 (2026-11-17)

docs/dimzip 파일 16개를 역할별 폴더로 이동했다. 하네스 이력은 00_project, 구현은 03_architecture, 형식 명세는 04_data, 빌드는 06_iac, 검증 기록은 10_test, 캡처는 02_screen/assets에 배치했다. 앞선 경로 보존 설명은 최초 복사 당시 기록이며 이번 이동으로 갱신되었다. 스킬 원본 두 벌과 사본의 결과 기록·명세 경로 및 SHA-256 목록을 갱신했다. 문서 상대 링크와 원본·사본 16개 파일의 내용 일치를 확인했다.
