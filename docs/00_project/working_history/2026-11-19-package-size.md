# 배포 크기 확인

2026-11-19. 런타임 포함 배포 폴더는 134.53 MiB다. 이전 설치 파일은 44.3 MiB이며 최신 빌드는 아니다. WPF 런타임을 포함하고 압축한 단일 실행 파일은 59.9 MiB였다.

런타임 종속 경량 ZIP `release/dimzip-light-227507ef3b0b44ff9794a36b13d0e254/DIMZIP-lightweight.zip`을 생성했다. 크기는 1,279,579바이트이며 Windows x64와 .NET 10 Desktop Runtime이 필요하다. Core 145개, 배포 파일 해시 검사가 통과했다. ZIP을 다시 해제해 10개 파일과 1개 폴더 및 SHA-256을 대조하고 실행 파일의 창 응답을 확인했다. 설치 프로그램 생성과 실제 설치 검사는 수행하지 않았다.

## 런타임 다운로드 안내

공식 [.NET 10 다운로드 페이지](https://dotnet.microsoft.com/ko-kr/download/dotnet/10.0)와 Desktop Runtime x64 선택 안내를 동봉한 경량 ZIP을 `release/dimzip-light-runtime-6836721687924c7f8e0ef9b1aa0f7e00/DIMZIP-lightweight.zip`에 생성했다. 1,279,752바이트이며 전체 재해제 후 10개 파일·1개 폴더 및 SHA-256을 대조했다. 격리된 런타임 경로에서 런타임 전체가 없을 때와 Desktop Runtime만 없을 때 실제 .NET apphost의 다운로드 안내가 표시되는 것을 확인했다. apphost 안내는 영어다.

## 기본 실행 파일 빌드 변경

`build-exe.cmd`의 기본 결과를 .NET 10 Desktop Runtime x64를 사용하는 단일 실행 파일로 변경했다. `release/app`에는 2,812,604바이트인 `Dimzip.exe`와 SHA-256 빌드 매니페스트가 생성됐다. 앱 DLL은 실행 파일에 포함된다. 기본 빌드와 `-SelfContained -DistributionDirectory app-candidate` 빌드에서 각각 Core 145개와 WPF 55개가 통과했고 패키지 무결성 검사도 통과했다. 단일 파일의 `--create` 인자와 런타임 누락 시 다운로드 안내를 확인했다. 설치기 빌드는 런타임 포함 구성을 사용하며 선택한 출력 폴더를 교체한다. Inno Setup 컴파일과 설치는 검증하지 않았다.

## 런타임 포함 설치 구성

사용자 요청에 따라 `build-exe.cmd` 기본값을 런타임 포함 빌드로 변경했다. Inno Setup LZMA2 압축으로 46,478,774바이트 설치 파일을 생성했다. Release 빌드 경고·오류 0건, Core 145개·WPF 55개 및 257개 배포 파일 SHA-256 검사가 통과했다. Windows에 설치 프로그램을 실행하는 검사는 수행하지 않았다. 경량 단일 파일은 `-FrameworkDependent` 옵션으로 생성한다.
