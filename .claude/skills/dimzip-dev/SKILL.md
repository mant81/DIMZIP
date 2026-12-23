---
name: dimzip-dev
description: DIMZIP WPF 앱 개발을 명세 확인·화면 구현·아카이브 안전성·검증 순으로 조율한다. 화면 수정, 압축 기능 추가, 오류 수정, 구현 보완과 부분 재실행에도 사용한다.
orchestrates: [dimzip-builder, dimzip-reviewer]
---

# DIMZIP 개발 하네스

`D:/ai/my_harness` 팩토리 1.9.2를 바탕으로 구성했다. 제품과 화면 기준은 `docs/01_feature/DIMZIP_SCREEN_SPEC.md`에서 확인한다. 문서 탐색은 `docs/README.md`에서 시작한다.

## 실행 모드: 서브 에이전트 생성·검증

빌더가 구현하고 리뷰어가 검증하는 순서로 진행한다. 독립적인 편집 범위만 병렬화한다. Claude는 `.claude/agents/*.md`와 Agent 도구, Codex는 `.codex/agents/*.toml`과 네이티브 서브 에이전트 도구로 매핑한다. 도구가 없으면 동일 역할을 순차 수행하고 독립 검증으로 주장하지 않는다. Codex 자동 실행 환경에서 이름 호출이 안 되면 정의의 지시를 직접 읽어 역할에 적용한다. Codex 모델은 세션 기본값을, Claude 모델은 팩토리 배치 결과를 따른다.

| 역할 | 스킬 | 출력 |
|---|---|---|
| dimzip-builder | dimzip-wpf, dimzip-archive-safety | 구현·검증·제한 |
| dimzip-reviewer | dimzip-qa, dimzip-archive-safety | 재현 가능한 결함·검증 결과 |

## 워크플로우

1. **컨텍스트 확인:** `docs/README.md`, 최신 결과서, 실제 소스를 읽어 신규·후속·부분 수정을 판별한다. 기존 결과와 사용자 변경을 보존한다. `scripts/harness-intake.mjs verify --orchestrator dimzip-dev`로 결선 확인을 수행한다.
2. **범위 결정:** 명세 수용 기준과 요청을 연결한다. WPF MVVM 화면과 표준 ZIP 처리, 미정인 DIMZ·7Z 지원을 구분한다. 이미 승인된 가역 개발은 진행하고 추가 비가역 작업은 별도로 판단한다.
3. **구현:** 빌더에게 범위와 입력 경로를 전달한다. UI·뷰모델·서비스 책임을 분리하고 처리 중 명령·실제 검사 상태·원본 보호를 지킨다. 미지원 포맷을 성공 처리하지 않는다.
4. **검증:** 리뷰어가 UI→뷰모델→서비스를 교차 비교하고 빌드와 범위에 맞는 테스트를 수행한다. 실제 데이터 처리는 임시 파일로 검증한다. 같은 런타임의 리뷰를 외부 독립 AI 검증으로 보고하지 않는다. 현재 외부 리뷰 엔진이 없어 외부 리뷰 스킬은 생성하지 않았다.
5. **결과 기록:** `docs/00_project/working_history/`에 구현·검증·한계와 다음 단계 참조를 남기고 `docs/README.md` 링크를 갱신한다. 임시 중간 자료는 `_workspace/`에 두며 결과서로 오인하지 않는다. 요청 없는 커밋·push·배포·파일 연결 변경은 수행하지 않는다.

## 데이터 흐름과 오류

요청·명세·PNG → 빌더 구현 → 리뷰어 검증 → 리더 통합 → 결과서. 각 역할은 근거 파일과 실행 결과를 전달한다. 실패 시 원본을 보존하고 환경 문제·미지원 기능·제품 오류를 구분한다. 재현되는 결함만 수정하고 필요한 검증을 다시 수행한다. 검사를 실행하지 못했으면 제한으로 기록한다.

## 완료 기준

<!-- harness-profile:completion sha256=048667578e15e65c82ffc9875a5a271b83ce6deeec967ca43825d0f2f2bb3934 -->
- 산출물 경로 존재 (`artifacts-present`)
<!-- /harness-profile:completion -->

실제 개발 인도에서는 여기에 빌드·요청 기능 검증 결과와 미지원·미검증 범위를 함께 보고한다.

## 리스크 등급

<!-- harness-profile:tier sha256=e18d1b091246ae63c968608d3146deab2739df6bffd3459b98d7323799b76e2f -->
단계 등급은 아래를 위에서부터 적용해 처음 맞는 것으로 정한다.
1. 단계 산출물이 비가역 목록에 닿는다 → 중대(critical) — 비가역: 모름 — 비가역으로 취급 (`unknown`)
2. 계약 변경·다도메인(SKILL.md 5-6 표) → 중대(critical)
3. 다파일·기능 추가 → 표준(standard)
4. 그 밖 → 경량(light)
하한: 실패 비용 = 오류 우선 → 코드·설계 단계는 최소 표준(standard)
<!-- /harness-profile:tier -->

## 승인 관문

<!-- harness-profile:approval sha256=2d080c0950f6fddd4bd29237e2b07bcc78717ec7f58a5dd86403012736b53f9f -->
- 「모름 — 비가역으로 취급」 직전 승인 (`before:unknown`)
- 중대 단계 승인 사다리(PRD→계획서→실행) (`ladder`)
- 자율 노브(_workspace/.autonomous): 허용하지 않음
<!-- /harness-profile:approval -->

이 블록은 미응답 기본값이다. 이미 사용자가 승인한 현재 폴더의 스킬 구성·가역 개발에는 재승인을 요구하지 않는다. 사용자 데이터 교체·영구 삭제·배포 등 새 비가역 작업에는 구체적 결과를 제시한다.

## 기존 자산

<!-- harness-profile:assets sha256=3dda7bad3783846dc5161782fcc27e7b9b0469e18f03da1f750daf17ee53bc13 -->
- 정책: 재사용 우선 — 에이전트 0·스킬 0 (`reuse`)
- 스캔된 에이전트(0): 없음
- 스캔된 스킬(0): 없음
<!-- /harness-profile:assets -->

## 테스트 시나리오

- 정상: 참고 PNG에 맞춘 도구 모음·탭·탐색·표·상태 바 수정 → 빌드 및 실제 가능한 화면 검증 → 결과서 경로 생성으로 `산출물 경로 존재` 충족.
- 오류: 지원하지 않는 DIMZ/7Z 처리를 요청 → 지원 범위를 확인하고 미지원 안내 유지 → 검사 통과를 꾸며내지 않음 → 기존 파일 보존과 한국어 안내 검증.
- 후속: 검색 후 탭 전환 오류 수정 → 탭별 상태를 재현·수정·회귀 검증하고 기존 다른 탭 상태 보존.
