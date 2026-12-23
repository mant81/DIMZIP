# DIMZIP 스킬 사본

[프로젝트 목차](../README.md) · [하네스 분석](../HARNESS_ANALYSIS.md)

2026-11-17에 Codex 실행 원본 .agents/skills의 DIMZIP 스킬 4개를 폴더 단위로 복사했습니다. scripts·references·프로파일·팀 구성표·숨김 .harness-manifest.json을 포함합니다.

| 스킬 | 책임 |
|---|---|
| [dimzip-dev](dimzip-dev/SKILL.md) | 명세 확인·구현·검증·기록 조율 |
| [dimzip-wpf](dimzip-wpf/SKILL.md) | WPF 화면·MVVM·탭별 상태 |
| [dimzip-archive-safety](dimzip-archive-safety/SKILL.md) | 원본 보호·경로 안전성·전체 재해제 검증 |
| [dimzip-qa](dimzip-qa/SKILL.md) | 명세 충족·실제 검사 상태·회귀 검증 |

이 폴더는 문서 열람·보존용 사본입니다. 실행 진입점은 저장소 루트 AGENTS.md와 .agents/skills이며 Claude는 CLAUDE.md와 .claude/skills를 사용합니다. 스킬 본문의 경로와 명령은 저장소 루트 기준입니다. 사본 위치에서 스크립트를 실행하거나 사본만 편집하여 실행 지침이 갱신되었다고 간주하지 않습니다.

원본 갱신 후 이 사본을 다시 복사하고 SHA-256 목록을 재생성합니다. [복사 SHA-256 목록](COPY_MANIFEST.json)은 원본 상대 경로와 사본 상대 경로, 해시를 기록합니다. 각 스킬에 동봉된 .harness-manifest.json은 팩토리 업데이트 기준선으로 목적이 다릅니다.