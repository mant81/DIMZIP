# DIMZIP 빌드 도구

상위 [README](../README.md)와 [문서 목차](../docs/README.md)에서 앱 사용법과 개발 기록을 확인한다.

| 경로 | 역할 |
|---|---|
| [build-exe.cmd](../build-exe.cmd) | Core·WPF 검증을 통과한 Windows x64 .NET Framework 4.8.1 앱 게시 |
| [restore.ps1](../scripts/restore.ps1) | [packages.xml](../build/packages.xml)의 고정 버전 패키지를 받고 SHA-256 확인 |
| [msbuild.ps1](../scripts/msbuild.ps1) | Windows 내장 .NET Framework MSBuild로 솔루션 빌드. `dotnet`을 사용하지 않음 |
| [Test-Package.ps1](Test-Package.ps1) | `release/app` 게시물과 빌드 매니페스트 검증 |
| [Test-PackageIntegrity.ps1](Test-PackageIntegrity.ps1) | 복사본의 변조·Framework 설정 누락·목록 외 파일을 검사기가 거부하는지 검증 |
| [build-installer.ps1](../build-installer.ps1) | 앱 재빌드·게시 검증 후 Inno Setup 설치 파일 및 SHA-256 생성 |
| [DIMZIP.iss](../installer/DIMZIP.iss) | 시스템 전체 설치 경로·파일·바로가기 정의 |

공통 빌드 설정은 [Dimzip.props](../build/Dimzip.props)와 [Dimzip.targets](../build/Dimzip.targets), 실행 설정은 [App.config](../build/App.config)에 있다. 패키지 버전을 바꾸면 `packages.xml`, `Dimzip.targets`의 참조 경로, `App.config`의 리디렉션을 함께 고친다. `Test-Package.ps1`이 리디렉션과 실제 DLL 버전을 대조한다.

Inno Setup은 설치 파일(`dimzip_inst_x64_<버전>.exe`)을 묶을 때만 쓴다. 앱 빌드에는 필요하지 않다. `build-exe.cmd`는 탐색기 메뉴 DLL을 함께 만들므로 Visual Studio C++ Build Tools가 필요하고, `build.cmd`에는 필요하지 않다.

앱 버전의 정본은 `src/Dimzip.Desktop/Dimzip.Desktop.csproj`의 `Version`이다. 설치 스크립트는 그 값을 읽어 컴파일러에 전달하므로 ISS 파일에 버전을 중복해서 적지 않는다.

```powershell
# .NET Framework 4.8.1 앱 게시
.\build-exe.cmd

# Inno Setup 6 컴파일러 경로를 지정해 설치 파일 생성
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1 -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'

# 게시물만 다시 검사
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\Test-Package.ps1 -AppDirectory .\release\app
```

설치 빌드는 필수 테스트를 건너뛰지 않는다. 컴파일러 탐색 순서는 `-Compiler`, `DIMZIP_ISCC` 환경 변수, 프로젝트의 `tools/vendor/InnoSetup/ISCC.exe`, Program Files의 Inno Setup 6 순서다. 컴파일러는 별도로 준비하며 다른 프로젝트의 도구를 복사하지 않는다.

일반 앱 게시물은 `release/app`에 있고, Inno Setup의 기본 입력은 `release/app-installer`이다. 설치 빌드는 `release/setup/dimzip_inst_x64_<버전>.exe`와 같은 이름의 `.sha256` 파일을 생성한다. 설치 파일의 ProductVersion이 프로젝트 버전과 일치해야 성공한다. SHA-256은 생성 시점 파일 무결성 확인용이며 게시자 서명을 대신하지 않는다.

EXE와 MSI의 기본 설치 대상은 64비트 Program Files의 `DIMZip`이며 관리자 권한이 필요하다. EXE는 시작 메뉴 바로가기와 선택적으로 바탕 화면 바로가기, 보내기 메뉴를 제공한다. 빌드 스크립트는 설치 파일을 생성한다.

PRD v2 대응 설치 정의에는 기본 해제된 sendto 작업이 추가되어 있습니다. 사용자가 선택하면 현재 사용자 보내기 폴더에 --create 인자를 가진 DIMZIP 바로가기를 만듭니다. 설치나 파일 연결 변경은 개발 작업에서 실행하지 않습니다. 보내기 폴더 상수는 [Inno Setup 공식 문서](https://jrsoftware.org/inno-setup/documentation/topic_consts.htm)의 usersendto 정의를 따릅니다. Windows 11 새 메뉴 셸 확장 지원과 구분합니다.
