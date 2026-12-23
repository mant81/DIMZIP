# 탭 없는 시작 화면과 작업 화면

2026-11-19. 사용자 요청에 따라 탭을 제거하고 한 창에 작업 하나를 표시한다. 시작 화면에는 `압축 파일 열기`와 `새 압축`을 중앙에 배치한다. 파일 목록과 작업용 도구 모음은 작업을 시작할 때 나타난다. [반디집 공식 시작 화면](https://kr.bandisoft.com/bandizip/screenshots/)

작업 화면은 열기·새 압축·압축 풀기·검사를 한 줄에 배치한다. `빠른 풀기`는 압축 풀기 메뉴로 이동하고, 보조 명령은 `더보기`에서 제공한다. 좌측 탐색 패널, 포맷별 바로가기, 미지원 암호 버튼과 고정 안전 모드 표시를 제거한다. 파일 목록이 창 너비를 모두 사용한다.

다른 압축 파일은 열기에 성공한 뒤 현재 작업 화면을 교체한다. 입력이나 설정을 변경한 새 압축 작업을 닫거나 바꿀 때 확인하며, 생성에 성공하면 작업 화면에서 결과 열기를 제공한다. 한꺼번에 여러 압축 파일을 열려는 경우 한 번에 하나씩 열도록 안내한다.

실제 WPF 창을 렌더링해 시작 화면과 파일 목록 배치를 확인했다. [시작 화면](../../02_screen/assets/single-workspace-start.png) · [파일 목록](../../02_screen/assets/single-workspace-open.png)

`build-exe.cmd -DistributionDirectory app-candidate`로 `release/app-candidate/Dimzip.exe`를 생성했다. Release 빌드는 경고·오류 0건이며, Core 102개와 WPF 38개, 패키지 SHA-256 검사가 통과했다. 760×520 창에서 새 압축 시작 버튼과 더보기 접근을 확인했다. 후보 실행 파일을 직접 열어 창 응답 상태를 확인했다.

## 시작 화면 후속 변경

상단 작업줄의 왼쪽에 `열기`와 `새 압축`을 배치했다. 본문 전체를 파일과 폴더를 끌어 놓는 영역으로 만들고 왼쪽 위에 사용법을 표시한다. [현재 시작 화면](../../02_screen/assets/workspace-drop-start.png)

`build-exe.cmd`로 `release/app/Dimzip.exe`를 생성했다. Release 빌드는 경고·오류 0건이며, Core 102개, WPF 38개, 패키지 SHA-256 검사가 통과했다. WPF 검사에서 시작 명령 배치와 작업을 닫은 후 시작 화면 복귀를 확인했다.

## 화면 재설계

시작 화면에서 압축 파일 열기와 새 압축 만들기를 세로 작업 행으로 제시하고 끌어 놓기 안내를 배치했다. 파일 목록에서는 압축 풀기를 강조하고, 새 압축 화면의 제목과 입력 배치를 정돈했다. [시작 화면](../../02_screen/assets/redesign-start.png) · [파일 목록](../../02_screen/assets/redesign-open.png) · [작은 창](../../02_screen/assets/redesign-small.png)

후보 실행 파일은 `build-exe.cmd -DistributionDirectory app-candidate`로 빌드했다. `scripts/check.ps1` 최종 검사에서 Release 경고·오류 0건, Core 102개, WPF 39개와 하네스 검사가 통과했다. 760×520 시작 화면과 새 압축 버튼 동작을 확인했다. 고배율 DPI와 스크린리더 수동 검증은 수행하지 않았다.

## 새 압축 화면 정리

압축할 항목 목록 아래에 저장 위치, 압축 형식과 수준을 정렬하고 실행·결과 영역을 배치했다. 작은 창에서도 저장 설정을 별도 스크롤 없이 확인할 수 있다. [새 압축 화면](../../02_screen/assets/create-layout.png) · [작은 창](../../02_screen/assets/create-layout-small.png)

`build-exe.cmd -DistributionDirectory app-candidate` 결과 Release 경고·오류 0건, Core 102개, WPF 39개 및 패키지 SHA-256 검사가 통과했다. 실제 WPF 창에서 760×520 레이아웃과 파일 생성 흐름을 확인했다. 고배율 DPI와 스크린리더 수동 검증은 수행하지 않았다.
