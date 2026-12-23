# 빌드 UI와 가로 배치 확인

## 확인 결과

- 배포 빌드는 `Dimzip.sln` Release 빌드, 필수 아카이브 안전성 검사, 실제 WPF smoke, 앱 게시 순서로 실행된다. WPF smoke는 게시 EXE 대신 `Dimzip.Desktop` 프로젝트를 참조해 현재 빌드된 `MainWindow`를 실행한다.
- 생성 모드 툴바는 `UniformGrid`를 사용해 버튼 열 폭을 강제로 같게 했고, 압축 파일 열기 모드는 `WrapPanel`을 사용했다. 창 너비가 변할 때 두 모드의 버튼 폭·줄바꿈이 달라 보이는 원인이었다. 두 모드가 `WrapPanel`을 공유하도록 변경했다.
- 화면 smoke 산출물은 `artifacts/main-window-small.png`, `artifacts/create-tab-small.png`, `artifacts/extraction-inline-small.png` 등이다. 이는 게시 전 현재 XAML을 실행한 결과다.

## 빌드 및 검증

- `build-exe.cmd -DistributionDirectory app-candidate` 성공, Release 빌드 경고 0 / 오류 0.
- 아카이브 안전성 검사 205개 통과, 실제 파일 WPF 검사 96개 통과.
- 후보 배포: `release/app-candidate/Dimzip.exe` (2026-11-22 15:28 생성, SHA-256 `FC2618BB679B297F25EBA4631881FA312BE11730B5A4896ED0BD31D84A651A42`).
- `release/app/Dimzip.exe`는 파일 시각이 하루 전이지만 현재 후보와 SHA-256은 동일하다. EXE 바이트 기준으로는 구 UI가 아니며, 날짜/폴더만으로 실제 실행 중인 앱 경로는 판별할 수 없다. 다른 경로의 설치본이나 이미 실행 중인 프로세스라면 후보 빌드와 다를 수 있다.

## 화면 배치 참고

툴바 외에 압축 탐색기 오른쪽의 추출 설정 패널은 XAML에서 300px로 고정된다. 좁은 창에서는 파일 목록이 그만큼 줄어든다. 이번 변경은 툴바 폭 불일치를 바로잡았고, 추출 패널의 반응형 폭은 별도 개선 대상으로 남긴다.
