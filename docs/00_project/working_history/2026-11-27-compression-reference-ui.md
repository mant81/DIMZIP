# 압축하기 참조 화면 적용

## 변경 사항

- [압축하기 기준 이미지](../../02_screen/압축.png)에 맞춰 파란 활성 메뉴와 실행 버튼, 세로 압축 형식 선택, 두 설정 카드, 저장 위치 영역을 배치했다. 파일·폴더 추가와 선택 삭제의 크기와 기준선을 맞췄다.
- 760×520과 640×500에서 저장 위치 제목과 입력란을 한 줄로 정렬했다. 작은 창에서 DIMZ 암호를 켜면 해당 형식에서 사용할 수 없는 분할 크기 행을 숨겨 파일 목록 공간을 확보한다.
- 미사용 메인 화면 목업을 삭제하고 연결된 문서와 WPF 개발 스킬의 참조를 제거했다. 압축하기 기준 이미지는 문서 목차에서 확인할 수 있다.

## 검증

- `dotnet build Dimzip.sln -c Release --no-restore`에서 경고 0개, 오류 0개를 확인했다.
- `dotnet run --project tests/Dimzip.Desktop.Smoke -c Release --no-build -- artifacts/compression-ui-cleanup/main-window.png`로 138개 검사를 통과했다. 실제 ZIP 분할 압축·해제와 SHA-256 대조, DIMZ 암호 설정과 저장, 기본 및 작은 창 배치를 확인했다.
- `dotnet run --project tests/Dimzip.Core.Tests -c Release --no-build`로 아카이브 안전성 검사 280개를 통과했다.
- 실제 WPF 화면을 828×913과 640×500에서 확인했다. 최소 크기에서 DIMZ 암호를 켠 상태로 파일 한 행과 저장 동작을 확인했다. 고배율 환경은 별도로 검증하지 않았다.
