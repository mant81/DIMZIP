# Dimzip.exe 실행 파일 이름 변경

2026-11-19. WPF 앱의 실행 파일 이름을 `Dimzip.exe`로 변경했다. 개발 빌드와 배포 빌드, 패키지 검사, 설치 바로가기, 현재 사용 안내에 같은 이름을 적용했다.

- `build.cmd`로 `artifacts/Dimzip/Dimzip.exe`를 생성했다.
- `build-exe.cmd`와 `build-exe.cmd -DistributionDirectory app-candidate`로 `release/app/Dimzip.exe`와 `release/app-candidate/Dimzip.exe`를 생성했다. Release 빌드는 경고 0건·오류 0건이었다. Core 100개, WPF 38개, 패키지 SHA-256 검사가 통과했다.
- `tools/Test-PackageIntegrity.ps1`으로 같은 크기의 파일 변조, 런타임 파일 누락, 목록에 없는 파일 추가를 모두 거부하는 것을 확인했다.
- Inno Setup 컴파일러가 없는 환경이라 설치 패키지 재빌드와 설치·업그레이드 검증은 미실행이다.
