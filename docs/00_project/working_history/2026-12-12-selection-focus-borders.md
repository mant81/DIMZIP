# 선택·포커스 테두리 제거

제목 표시줄의 도움말 버튼을 비롯해 DIMZip 화면에서 선택하거나 포커스를 옮길 때 나타나던 강조 테두리를 제거했다. 선택 항목과 키보드 포커스는 배경색으로 구분한다.

## 검증

- `dotnet build Dimzip.sln -c Release --no-restore` 성공. 경고와 오류 각 0개.
- `dotnet run --project tests/Dimzip.Desktop.Smoke -c Release --no-build --no-restore`로 WPF 검사 171개 통과. 선택된 압축 형식의 배경색과 테두리 제거를 확인하는 회귀 검사를 추가했다. 시작·압축 화면의 캡처를 확인했다.
- `dotnet run --project tests/Dimzip.Core.Tests -c Release --no-build --no-restore`로 아카이브 안전성 검사 280개 통과.
- 하네스 연결 검사는 통과했다. 문서 링크 검사는 기존 `docs/01_feature/README.md`의 `page.png` 링크 대상 누락으로 중단됐다.

## 다음 단계 참조

공통 화면 스타일은 `src/Dimzip.Desktop/App.xaml`에 있다. 화면별 선택 표시는 `src/Dimzip.Desktop/Views/MainWindow.xaml`과 `src/Dimzip.Desktop/Views/RecoveryKeyManagerWindow.xaml`에서 확인할 수 있다.
