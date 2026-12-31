# DIMZip 개발 문서

상위 [문서 목차](../../README.md)에서 화면 명세와 참고 이미지를 확인한다.

| 기록 | 문서 |
|---|---|
| 하네스 구성·검증 | [2026-11-13 하네스 결과](2026-11-13-harness.md) |
| 앱 구현·검증·지원 범위 | [2026-11-13 구현 결과](../../03_architecture/working_history/2026-11-13-implementation.md) |
| 빌드 스크립트·실행 결과 | [2026-11-13 빌드 결과](../../06_iac/working_history/2026-11-13-build.md) |
| 무결성 우선·실패 복구·최신 검증 | [2026-11-13 무결성 강화](../../10_test/working_history/2026-11-13-integrity.md) |
| 샘플 제거·현재 화면·실제 ZIP 검증 | [2026-11-13 실제 동작 결과](../../10_test/working_history/2026-11-13-real-startup.md) |
| 런타임 포함 실행 파일·설치 빌드 | [2026-11-15 ASnapdo 참조 빌드 기반](../../06_iac/working_history/2026-11-15-build-foundation.md) |
| DIMZ v1 컨테이너 | [DIMZ 형식 명세](../../04_data/DIMZ_FORMAT_V1.md) | DIMZip 전용 헤더·ZIP payload·SHA-256 및 지원 범위 |
| ZIP 한글 파일명 표시 수정 | [2026-11-19 결과](2026-11-19-korean-zip-names.md) | UTF-8 플래그가 없는 ZIP 이름의 CP949 해석 및 빌드 결과 |
| EXE 아이콘 | [2026-11-19 결과](2026-11-19-executable-icon.md) | 멀티사이즈 ICO 내장 및 메인 창 아이콘 적용 |
| 새 압축 화면 정리 | [2026-11-19 결과](2026-11-19-create-screen-cleanup.md) | 첨부 기준 여백·빈 상태·설정 카드·실행 영역 정돈 |
| 탐색기 우클릭 압축 | [2026-11-19 결과](2026-11-19-explorer-compress-menu.md) | 파일/폴더 단일 선택 ZIP·7Z 생성 메뉴와 설치 연동 |
| ZIP·7Z·DIMZ 구현/검증 | [2026-11-15 압축 형식 지원](../../10_test/working_history/2026-11-15-archive-formats.md) | 7Z 생성과 DIMZ v1 생성·열기·검사·해제, 회귀 수 및 배포 결과 |
| 탐색기에서 항목·형식 확인 후 생성 | [2026-11-15 생성 흐름](../../10_test/working_history/2026-11-15-create-confirmation.md) |
| 화면 | [메인](../../02_screen/assets/main-window.png) · [작은 창](../../02_screen/assets/main-window-small.png) · [다크](../../02_screen/assets/main-window-dark.png) |

구현현황과 빌드·동작 검증 결과를 `working_history/` 결과서에 기록하고 이 목차에 연결한다. 성공한 검사와 수행하지 못한 검사를 구분한다.
- [PRD v2 개발 계획·수용 기준](2026-11-17-prd-plan.md)
- [시작 화면·새 압축 화면 UI 정리](2026-11-20-main-page-ui.md)
- [새 압축 설정과 DIMZ 암호화](2026-11-21-encrypted-dimz.md)
- [PRD v2 구현·검증·잔여 요구](2026-11-17-prd-implementation.md)
- [DIMZ 저장 전 무결성 검증 강화](2026-11-19-dimz-integrity.md)
- [Dimzip.exe 실행 파일 이름 변경](2026-11-19-dimzip-executable.md)
- [압축 풀기 화면 개선](2026-11-19-quick-extract.md)
- [탭 없는 시작 화면과 작업 화면](2026-11-19-single-workspace.md)
- [TAR 지원 및 안전성 검증](2026-11-19-tar-support.md)
- [압축 진행 및 결과 확인](2026-11-19-creation-progress.md)
- [DIMZ v2 Zstandard 전환](2026-11-19-dimz-v2.md)
- [배포 크기 확인](2026-11-19-package-size.md)

- [page.png 압축 설정·단일 암호 입력](2026-11-21-page-password-ui.md)

- [압축 풀기 UX 구분](2026-11-21-extract-ux.md)
- [빌드 UI·가로 배치 확인](2026-11-22-build-ui-layout.md)
- [압축 파일 탐색과 풀기 UX](2026-11-22-archive-browser-ux.md)
- [압축하기와 압축 풀기 화면](2026-11-23-compression-extraction-ui.md)
- [압축 풀기 파일 선택과 열기 오류](2026-11-24-extraction-file-picker.md)
- [화면 글자 크기 조정](2026-11-24-typography.md)
- [버튼 스타일 정리](2026-11-24-button-styles.md)
- [화면 검사 격리와 버튼 크기 통일](2026-11-24-smoke-isolation.md)
- [밝은 테마 적용](2026-11-24-light-only.md)
- [기본 7Z 저장 검증 오류 수정](2026-11-24-sevenzip-save-validation.md)
- [설정 정보 화면](2026-11-24-settings-information.md)
- [SharpCompress 0.50.11 적용](2026-11-24-sharpcompress-05011.md)
- [추가 압축 해제 형식](2026-11-25-additional-extraction-formats.md)
- [압축 해제 결과 정보와 압축 완료 창 원복](2026-11-25-result-capacity.md)
- [ZIP·7Z·RAR 분할 압축과 해제](2026-11-27-split-archives.md)

- 개발 중간 자료 보관: `workspace-archive/` (저장소에 올리지 않는 로컬 자료)

- [압축하기 참조 화면 적용](2026-11-27-compression-reference-ui.md)
- [압축 설정 UI·UX 정리](2026-11-30-compression-settings-ux.md)
- [압축 풀기 참조 화면 적용](2026-12-01-extraction-reference-ui.md)
- [압축하기 참조 화면 보완](2026-12-01-compression-reference-ui.md)
- [시작 화면과 작업 화면의 제목 표시줄 통일](2026-12-02-shared-title-bar.md)
- [선택·포커스 테두리 제거](2026-12-12-selection-focus-borders.md)
- [설치 후 탐색기 우클릭 압축·풀기](2026-12-12-explorer-context-menu.md)
- [탐색기 우클릭 빠른 압축 메뉴 0.1.3](2026-12-12-explorer-quick-compression.md)
- [탐색기 압축 파일 우클릭 메뉴 0.1.4](2026-12-12-explorer-extraction-menu.md)
- [DIMZip 0.1.5 설치 용량 개선](2026-12-13-install-size.md)
- [DIMZip 오프라인 설치 파일 다운로드 크기 개선](2026-12-15-offline-installer-download.md)
- [도움말 성능 테스트 결과](2026-12-15-performance-results-in-app.md)
- [탐색기 우클릭 새 폴더](2026-12-15-explorer-new-folder.md)
- [탐색기 새 폴더 메뉴 위치 개선](2026-12-16-explorer-new-folder-position.md)
- [64비트 Program Files 설치](2026-12-16-program-files-install.md)
- [설치 프로그램의 한글 제품 이름](2026-12-16-installer-korean-name.md)
- [시작 메뉴의 딤집 폴더와 바로가기](2026-12-16-start-menu-folder.md)
- [프로그램 제거 또는 변경의 이름과 게시자](2026-12-16-programs-and-features-metadata.md)

- [.NET Framework 4.8.1 전환과 TAR 호환성](2026-12-23-net481.md)
- [7Z 단일 파일 압축 취소](2026-12-24-7z-cancel.md)
- [탐색기 MP4 빠른 압축 및 진행 표시](2026-12-24-quick-mp4.md)
- [개인 복구키 상태와 관리 화면](2026-12-24-recovery-ui.md)
- [압축 풀기 상단 메뉴 통일](2026-12-24-toolbar.md)
- [APK 열기와 해제](2026-12-24-apk.md)
- [ZIP 확장자의 7Z 열기 및 취소](2026-12-23-open-sevenzip.md)
- [작업 표시줄 진행률과 완료 표시](2026-12-25-taskbar.md)
- [확장자 선택과 아이콘 적용](2026-12-25-icon-settings.md)
- [압축 파일 형식별 아이콘](2026-12-25-icons.md)
- [탐색기 진행 창 최소화](2026-12-25-minimize.md)
- [EXE 설치 언어와 저작권 안내](2026-12-25-installer.md)
- [압축 풀기 화면 글꼴 가독성](2026-12-23-extract-typography.md)
- [탐색기에서 딤집으로 압축하기 저장 위치](2026-12-28-explorer-create-location.md)
- [기본 앱 설정 수동 실행](2026-12-29-manual-default-apps.md)
- [압축 확장자 등록 확인](2026-12-28-extension-registration-check.md)
- [탐색기 빠른 압축 예상 시간](2026-12-28-quick-progress-eta.md)
- [탐색기 메뉴 제거와 재부팅 시 DLL 정리](2026-12-29-explorer-menu-uninstall.md)
- [확장자 적용 후 Windows 기본 앱 연결](2026-12-30-default-app-guidance.md)
- [.NET Framework 4.8.1 전용 빌드와 압축 해제 결함 수정](2026-12-30-framework-build.md)
- [260자를 넘는 경로 지원](2026-12-30-long-paths.md)
- [압축 풀기 속도와 진행 표시](2026-12-30-extraction-speed.md)
- [기능 점검: 링크 오류, 진행 창, 작업 로그, 화면 스타일](2026-12-30-feature-check.md)

[간결한 UI 개선 결과](simple-ui.md)

- [설치 폴더 표기 통일](2026-12-30-install-folder-case.md)

- [표준 분할 ZIP 생성](2026-12-31-split-zip.md)
- [폴더 압축 진행률과 예상 시간](2026-12-31-folder-progress.md)
