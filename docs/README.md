# DIMZip 문서

[용량과 지원 형식 가이드](01_feature/DIMZIP_USAGE_GUIDE.md)

[<img src="02_screen/brand/MainMark.png" width="40" alt="DIMZip">](02_screen/brand/README.md) [로고와 압축 파일 아이콘 11종](02_screen/brand/README.md)

문서는 역할별 하네스 구조로 분류합니다. 문서 추가·이동 시 해당 분류 README와 필요한 상위 목차를 갱신합니다.

| 분류 | 역할 |
|---|---|
| [00_project](00_project/README.md) | 계획·개발 규칙·협업·이력 |
| [01_feature](01_feature/README.md) | 기획·기능 요구사항·업무 규칙·범위 |
| [02_screen](02_screen/README.md) | 메뉴·화면 정의·목업·캡처 |
| [03_architecture](03_architecture/README.md) | 시스템·모듈 구조·기술 결정 |
| [04_data](04_data/README.md) | 데이터 모델·저장 형식·무결성 |
| [05_api](05_api/README.md) | API·요청/응답·오류·공통 계약 |
| [06_iac](06_iac/README.md) | 인프라·환경 구성·배포 |
| [07_integration](07_integration/README.md) | 외부 시스템·업무 간 연계 |
| [08_nonfunctional](08_nonfunctional/README.md) | 성능·가용성·복구·운영 품질 |
| [09_security](09_security/README.md) | 데이터 보호·경로 안전성·감사 정책 |
| [10_test](10_test/README.md) | 테스트 계획·품질 게이트·검증 결과 |

제품 요구사항은 [최종 PRD](01_feature/DIMZIP_FINAL_PRD.md), 화면 기준은 [화면 명세](01_feature/DIMZIP_SCREEN_SPEC.md)에서 확인합니다.

[하네스 분석](00_project/HARNESS_ANALYSIS.md) · [스킬 사본](00_project/skills/README.md) · [기존 구현·검증 기록](00_project/working_history/README.md)

[오픈소스 구성 요소](03_architecture/OPEN_SOURCE_LIBRARIES.md)

[성능 테스트 결과 — DIMZip·반디집·알집](10_test/DIMZIP_PERFORMANCE_RESULTS.md)

개발 문서·결과서·화면 캡처는 역할별 분류 폴더로 이동했습니다. 결과서의 검사 기록은 기록 당시 범위이며 현재 상태의 검사 통과를 뜻하지 않습니다.
- [PRD v2 개발 계획·수용 기준](00_project/working_history/2026-11-17-prd-plan.md)
- [시작 화면·새 압축 화면 UI 정리](00_project/working_history/2026-11-20-main-page-ui.md)
- [PRD v2 구현·검증·잔여 요구](00_project/working_history/2026-11-17-prd-implementation.md)
- [DIMZ 저장 전 무결성 검증 강화](00_project/working_history/2026-11-19-dimz-integrity.md)
- [Dimzip.exe 실행 파일 이름 변경](00_project/working_history/2026-11-19-dimzip-executable.md)
- [압축 풀기 화면 개선](00_project/working_history/2026-11-19-quick-extract.md)
- [탭 없는 시작 화면과 작업 화면](00_project/working_history/2026-11-19-single-workspace.md)
- [TAR 지원 및 안전성 검증](00_project/working_history/2026-11-19-tar-support.md)
- [압축 진행 및 결과 확인](00_project/working_history/2026-11-19-creation-progress.md)
- [DIMZ v2 Zstandard 전환](00_project/working_history/2026-11-19-dimz-v2.md)
- [새 압축 설정과 DIMZ 암호화](00_project/working_history/2026-11-21-encrypted-dimz.md)
- [배포 크기 확인](00_project/working_history/2026-11-19-package-size.md)
- [ZIP 한글 파일명 표시 수정](00_project/working_history/2026-11-19-korean-zip-names.md)
- [EXE 아이콘 적용](00_project/working_history/2026-11-19-executable-icon.md)
- [새 압축 화면 정리](00_project/working_history/2026-11-19-create-screen-cleanup.md)
- [탐색기 파일·폴더 우클릭 압축 메뉴](00_project/working_history/2026-11-19-explorer-compress-menu.md)

- [page.png 압축 설정·단일 암호 입력](00_project/working_history/2026-11-21-page-password-ui.md)

- [압축 풀기 UX 구분](00_project/working_history/2026-11-21-extract-ux.md)
- [압축 파일 탐색과 풀기 UX](00_project/working_history/2026-11-22-archive-browser-ux.md)
- [압축하기와 압축 풀기 화면](00_project/working_history/2026-11-23-compression-extraction-ui.md)
- [압축 풀기 파일 선택과 열기 오류](00_project/working_history/2026-11-24-extraction-file-picker.md)
- [화면 글자 크기 조정](00_project/working_history/2026-11-24-typography.md)
- [버튼 스타일 정리](00_project/working_history/2026-11-24-button-styles.md)
- [화면 검사 격리와 버튼 크기 통일](00_project/working_history/2026-11-24-smoke-isolation.md)
- [밝은 테마 적용](00_project/working_history/2026-11-24-light-only.md)
- [기본 7Z 저장 검증 오류 수정](00_project/working_history/2026-11-24-sevenzip-save-validation.md)
- [설정 정보 화면](00_project/working_history/2026-11-24-settings-information.md)
- [SharpCompress 0.50.11 적용](00_project/working_history/2026-11-24-sharpcompress-05011.md)
- [추가 압축 해제 형식](00_project/working_history/2026-11-25-additional-extraction-formats.md)
- [압축 해제 결과 정보와 압축 완료 창 원복](00_project/working_history/2026-11-25-result-capacity.md)
- [ZIP·7Z·RAR 분할 압축과 해제](00_project/working_history/2026-11-27-split-archives.md)

[기존 작업 자료: 화면](02_screen/working_history/README.md) · [검증](10_test/working_history/README.md) · 개발 중간 자료(`00_project/working_history/workspace-archive/`, 저장소에 올리지 않는 로컬 자료)

- [압축하기 참조 화면 적용](00_project/working_history/2026-11-27-compression-reference-ui.md)
- [압축 설정 UI·UX 정리](00_project/working_history/2026-11-30-compression-settings-ux.md)
- [압축 풀기 참조 화면 적용](00_project/working_history/2026-12-01-extraction-reference-ui.md)
- [압축하기 참조 화면 보완](00_project/working_history/2026-12-01-compression-reference-ui.md)
- [시작 화면과 작업 화면의 제목 표시줄 통일](00_project/working_history/2026-12-02-shared-title-bar.md)
- [선택·포커스 테두리 제거](00_project/working_history/2026-12-12-selection-focus-borders.md)
- [설치 후 탐색기 우클릭 압축·풀기](00_project/working_history/2026-12-12-explorer-context-menu.md)
- [탐색기 우클릭 빠른 압축 메뉴 0.1.3](00_project/working_history/2026-12-12-explorer-quick-compression.md)
- [탐색기 압축 파일 우클릭 메뉴 0.1.4](00_project/working_history/2026-12-12-explorer-extraction-menu.md)
- [DIMZip 0.1.5 설치 용량 개선](00_project/working_history/2026-12-13-install-size.md)
- [DIMZip 오프라인 설치 파일 다운로드 크기 개선](00_project/working_history/2026-12-15-offline-installer-download.md)
- [도움말 성능 테스트 결과](00_project/working_history/2026-12-15-performance-results-in-app.md)
- [탐색기 우클릭 새 폴더](00_project/working_history/2026-12-15-explorer-new-folder.md)
- [탐색기 새 폴더 메뉴 위치 개선](00_project/working_history/2026-12-16-explorer-new-folder-position.md)
- [64비트 Program Files 설치](00_project/working_history/2026-12-16-program-files-install.md)
- [설치 프로그램의 한글 제품 이름](00_project/working_history/2026-12-16-installer-korean-name.md)
- [시작 메뉴의 딤집 폴더와 바로가기](00_project/working_history/2026-12-16-start-menu-folder.md)
- [프로그램 제거 또는 변경의 이름과 게시자](00_project/working_history/2026-12-16-programs-and-features-metadata.md)

- [.NET Framework 4.8.1 전환과 TAR 호환성](00_project/working_history/2026-12-23-net481.md)
- [7Z 단일 파일 압축 취소](00_project/working_history/2026-12-24-7z-cancel.md)
- [탐색기 MP4 빠른 압축 및 진행 표시](00_project/working_history/2026-12-24-quick-mp4.md)
- [개인 복구키 상태와 관리 화면](00_project/working_history/2026-12-24-recovery-ui.md)
- [압축 풀기 상단 메뉴 통일](00_project/working_history/2026-12-24-toolbar.md)
- [APK 열기와 해제](00_project/working_history/2026-12-24-apk.md)
- [ZIP 확장자의 7Z 열기 및 취소](00_project/working_history/2026-12-23-open-sevenzip.md)
- [작업 표시줄 진행률과 완료 표시](00_project/working_history/2026-12-25-taskbar.md)
- [확장자 선택과 아이콘 적용](00_project/working_history/2026-12-25-icon-settings.md)
- [압축 파일 형식별 아이콘](00_project/working_history/2026-12-25-icons.md)
- [탐색기 진행 창 최소화](00_project/working_history/2026-12-25-minimize.md)
- [EXE 설치 언어와 저작권 안내](00_project/working_history/2026-12-25-installer.md)
- [압축 풀기 화면 글꼴 가독성](00_project/working_history/2026-12-23-extract-typography.md)
- [탐색기에서 딤집으로 압축하기 저장 위치](00_project/working_history/2026-12-28-explorer-create-location.md)
- [기본 앱 설정 수동 실행](00_project/working_history/2026-12-29-manual-default-apps.md)
- [압축 확장자 등록 확인](00_project/working_history/2026-12-28-extension-registration-check.md)
- [탐색기 빠른 압축 예상 시간](00_project/working_history/2026-12-28-quick-progress-eta.md)
- [탐색기 메뉴 제거와 재부팅 시 DLL 정리](00_project/working_history/2026-12-29-explorer-menu-uninstall.md)
- [확장자 적용 후 Windows 기본 앱 연결](00_project/working_history/2026-12-30-default-app-guidance.md)
- [.NET Framework 4.8.1 전용 빌드와 압축 해제 결함 수정](00_project/working_history/2026-12-30-framework-build.md)
- [260자를 넘는 경로 지원](00_project/working_history/2026-12-30-long-paths.md)
- [압축 풀기 속도와 진행 표시](00_project/working_history/2026-12-30-extraction-speed.md)
- [기능 점검: 링크 오류, 진행 창, 작업 로그, 화면 스타일](00_project/working_history/2026-12-30-feature-check.md)

[간결한 UI 개선 결과](00_project/working_history/simple-ui.md)

- [설치 폴더 표기 통일](00_project/working_history/2026-12-30-install-folder-case.md)

- [표준 분할 ZIP 생성](00_project/working_history/2026-12-31-split-zip.md)
- [폴더 압축 진행률과 예상 시간](00_project/working_history/2026-12-31-folder-progress.md)
