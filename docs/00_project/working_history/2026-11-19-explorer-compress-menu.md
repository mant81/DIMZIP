# 탐색기 파일·폴더 우클릭 압축 메뉴

일자: 2026-11-19. 요청 기준: Windows 탐색기의 파일/폴더 컨텍스트 메뉴에서 바로 ZIP 또는 7Z 압축.

## 변경

- `--quick-create .zip|.7z <경로>`를 추가해 파일 또는 폴더 하나를 선택한 폴더와 같은 위치에 압축한다. 이름은 원본 항목명을 사용하며 출력 충돌 또는 입력 파일 자체와 충돌하면 `(2)`, `(3)` 등 새 이름을 사용한다.
- 압축은 기존 `ArchiveService.CreateAsync` 경로를 통과한다. 압축 생성 중 진행 창, 취소, 저장 전 전체 재해제·SHA-256·목록 검증을 유지한다.
- Inno Setup에 현재 사용자(HKCU)용 `*` 파일 및 `Directory` 폴더 정적 메뉴를 추가했다. ZIP/7Z 항목을 제공하며 설치 작업에서 기본 선택 상태로 두고, 설치 해제 시 DIMZip 메뉴 키를 제거한다.
- 기존 `SendTo` 바로가기와 `--create` 화면 진입 동작은 유지했다. 현재 PC에 설치하거나 레지스트리를 변경하지 않았다.

## 확인 및 한계

- `dotnet build Dimzip.sln --no-restore --configuration Release`: 성공, 경고 0개.
- 별도 `artifacts/context-menu-app-candidate` 경로에 self-contained win-x64 앱을 publish했고, 그 앱을 입력으로 Inno Setup 후보 설치기를 컴파일했다. 기존 `release/app` 및 설치된 앱은 변경하지 않았다.
- 앱 테스트와 실제 파일/폴더 압축, 설치·제거, 탐색기 메뉴 표시는 실행하지 않았다.
- 컨텍스트 메뉴는 단일 파일 또는 폴더 선택을 지원한다. Windows 11 기본 메뉴의 실제 노출 위치는 확인하지 않았다. 정적 Shell verb는 Windows의 컨텍스트 메뉴 기능을 사용하며, 최신 Windows 메뉴와 기존 메뉴 표시 위치는 OS 버전에 따라 달라질 수 있다.

[Microsoft Shell shortcut menu verbs](https://learn.microsoft.com/en-us/windows/win32/shell/context) · [Microsoft verb selection model](https://learn.microsoft.com/en-us/windows/win32/shell/how-to-employ-the-verb-selection-model)

[개발 문서 목차](../README.md) · [전체 문서 목차](../../README.md)
