# DIMZip

[용량과 지원 형식 가이드](docs/01_feature/DIMZIP_USAGE_GUIDE.md)

[<img src="docs/02_screen/brand/MainMark.png" width="56" alt="DIMZip 로고">](docs/02_screen/brand/README.md)

Windows용 아카이브 관리 앱. C# · .NET Framework 4.8.1 · WPF · MVVM.

**최우선 기준은 압축 파일의 무결성과 정상 해제입니다.** 생성·수정 시 전체 데이터를 다시 해제해 CRC·원본 SHA-256·파일 및 폴더 목록을 비교한 뒤 저장합니다. 해제한 임시 파일도 저장 후 재확인하며, 실패·취소 시 원본 보존을 우선합니다.

파일 추가·삭제 후에는 같은 폴더에 `이름.dimzip-backup-고유값.zip`으로 이전 ZIP을 보존합니다. 일반 ZIP으로 열어 복구할 수 있으며 자동 삭제하지 않으므로 보관 공간이 추가로 필요합니다.

## 실행

Windows 11 22H2 이상에 기본 제공되는 .NET Framework 4.8.1을 사용합니다. EXE와 MSI는 설치 전에 Framework 버전을 확인하며 .NET 10 런타임을 포함하지 않습니다. 소스 빌드도 Windows에 들어 있는 .NET Framework 4.8.1의 MSBuild로만 하며 .NET SDK, `dotnet` 명령, Visual Studio가 필요하지 않습니다.

Windows 내장 `csc.exe`는 C# 5까지만 지원하므로, .NET Framework에서 실행되는 C# 컴파일러 패키지(`Microsoft.Net.Compilers.Toolset`)를 대신 사용합니다. 첫 빌드 때 [build/packages.xml](build/packages.xml)에 적힌 패키지를 nuget.org에서 `packages/`로 받고 SHA-256을 확인합니다. 이후에는 인터넷 연결이 필요 없습니다.

ASnapdo의 실행 파일/설치 파일 빌드 분리와 `release/app`, `release/setup` 구조를 적용했습니다.

```powershell
# 배포용 Windows x64 앱: 아카이브 안전성 + 실제 WPF 검증 후 생성
.\build-exe.cmd

# 기존 앱이 실행 중이면 별도 배포 후보 생성
.\build-exe.cmd -DistributionDirectory app-candidate

# 설치 파일을 만들 때만 Inno Setup 6이 필요합니다. 앱 빌드에는 필요하지 않습니다.
# 위 검증/빌드를 다시 수행한 뒤 패키징
powershell -NoProfile -ExecutionPolicy Bypass -File build-installer.ps1 -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'

# 별도 후보 폴더로 설치 파일 생성
powershell -NoProfile -ExecutionPolicy Bypass -File build-installer.ps1 -Compiler 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' -DistributionDirectory app-candidate
```

배포 실행 파일은 `release/app/Dimzip.exe`, 후보 빌드는 `release/app-candidate/Dimzip.exe`, 설치 파일은 `release/setup/dimzip_inst_x64_<버전>.exe`입니다. 직접 배포할 때는 설정 파일과 DLL을 포함한 앱 폴더 전체를 보관하세요. EXE와 MSI 설치 파일은 Windows 시스템의 64비트 Program Files 폴더 아래 `DIMZip`에 설치하며 관리자 권한이 필요합니다. 기본 Windows 구성의 설치 경로는 `C:\Program Files\DIMZip`입니다.

EXE 설치 마법사에서 한국어 또는 영어를 선택하면 MIT 라이선스 동의 화면, 설치 옵션, 시작 메뉴와 보내기 바로가기에 해당 언어가 적용됩니다. 앱 화면은 한국어로 유지됩니다.

설치 파일 빌드는 기본적으로 앱을 `release/app-installer`에 게시합니다. 같은 파일로 MSI를 만들려면 EXE 빌드 후 다음 명령을 실행하세요.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build-msi.ps1 -AppDirectory .\release\app-installer
```

0.1.8 이하의 사용자별 설치본을 사용 중이라면 Windows 설정의 설치된 앱에서 DIMZip을 제거한 뒤 0.1.9 이상을 설치하세요. EXE와 MSI를 전환할 때도 기존 패키지를 제거한 뒤 새 패키지를 설치하세요.

버전은 Desktop csproj의 `Version` 한 곳에서 관리합니다. 파일별 SHA-256은 각 게시 폴더의 `build-manifest.json`, 설치 파일 해시는 `.exe.sha256`에 기록됩니다. 기본 설치 게시물을 확인하려면 `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Package.ps1 -AppDirectory release/app-installer`를 실행하세요. [빌드 도구](tools/README.md)에 컴파일러 설정을 정리했습니다.

기존 개발용 빌드는 다음 명령으로 복원 → Release 빌드 → 압축 안전성 검증 → 개발용 실행 파일 생성을 진행합니다. 안전성 검증이 실패하면 실행 파일 생성을 중단합니다.

```powershell
.\build.cmd
```

PowerShell 스크립트를 직접 실행하거나 Debug 빌드를 선택할 수도 있습니다.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1
.\build.cmd -Configuration Debug
```

Release 출력은 `artifacts/Dimzip/`, Debug 출력은 `artifacts/Dimzip-Debug/`입니다. 어느 작업 폴더에서 호출해도 프로젝트 루트를 기준으로 빌드하며, 실패 시 종료 코드 1을 반환합니다. WPF 화면과 하네스를 포함한 전체 검증은 아래 명령으로 실행합니다.

개발 중 직접 실행:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/restore.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/msbuild.ps1
.\src\Dimzip.Desktop\bin\Release\net481\Dimzip.exe
```

시작 화면의 `압축 파일 열기` 또는 `새 압축 만들기`로 시작하세요. ZIP 경로를 실행 인수로 전달하거나 화면에 파일을 끌어 놓을 수도 있습니다. 한 창에는 압축 파일 또는 새 압축 작업 하나를 표시합니다.



## 분할 ZIP

ZIP64 분할 생성을 지원합니다. 기본 작업 한도는 단일 파일 16 GiB, 전체 해제 크기 64 GiB, 항목 10만 개, 볼륨 1만 개입니다. 중앙 디렉터리와 종료 기록이 마지막 볼륨 하나에 들어가야 합니다. 항목이 많아 저장할 수 없으면 분할 크기를 늘리세요.

모든 조각을 한 폴더에 두고 마지막 `.zip`을 엽니다. 새 ZIP은 `.z01`, `.z02` 순으로 조각을 만들며 별도 JSON 파일이 없습니다. 분할 크기 이내이면 일반 ZIP 한 개만 만듭니다. 예전에 만든 `.zip.001` 세트는 검증 파일과 함께 보관하고 첫 조각을 엽니다.

## 구현 범위

- 폴더 탐색, 압축 내부 검색, 정렬, 다중 선택, 빠른 풀기
- APK 파일은 확장자를 바꾸지 않고 열기·ZIP 데이터 검사·해제가 가능합니다. Android 앱 서명 검증과 APK 편집·생성은 지원하지 않습니다.
- ZIP 열기·생성·해제·추가·삭제·CRC 무결성 검사, 비동기 작업과 취소
- TAR, TAR.GZ 및 TGZ 생성·열기·해제. 파일별 체크섬이 없는 TAR의 검사 결과는 확인 불가로 표시합니다. RAR은 읽기·해제를 지원하며 별도 설치된 WinRAR의 `Rar.exe`로 분할 생성할 수 있습니다. GZ, BZ2, XZ, ZST/ZSTD는 단일 파일 압축의 열기·해제를 지원합니다. TAR.BZ2, TAR.XZ, TAR.ZST와 다중 멤버 GZip은 지원하지 않습니다.
- 최근 파일·즐겨찾기·작업 기록, 창 크기 저장
- 비암호 7Z와 DIMZ의 생성·열기·검사·해제를 제공합니다. DIMZ에서 암호를 사용하면 파일 내용과 목록을 함께 보호하는 v3 형식으로 저장합니다. DIMZ는 개인 복구키를 지원합니다. ZIP·7Z 암호화 생성은 지원하지 않습니다. [DIMZ 암호화 형식](docs/04_data/DIMZ_FORMAT_V3.md)
- 기본 해제 정책은 기존 파일 보존. 충돌 시 중단하며 원본 파일을 덮어쓰지 않습니다.

## 검증

```powershell
.\tests\Dimzip.Core.Tests\bin\Release\net481\Dimzip.Core.Tests.exe
.\tests\Dimzip.Desktop.Smoke\bin\Release\net481\Dimzip.Desktop.Smoke.exe
```

일괄 검증은 `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check.ps1`로 실행합니다. UI 검증은 사용자 설정을 변경하지 않고 화면을 렌더링합니다.

모든 빌드는 임시 폴더에서 검증한 뒤 출력 폴더를 교체하며, 동시 빌드/패키징은 배타 잠금으로 차단합니다.

문서 목차는 [docs/README.md](docs/README.md)를 기준으로 관리합니다. 개발 하네스 진입점은 [AGENTS.md](AGENTS.md)입니다.

## PRD v2 개발

개발 기준은 [최종 PRD](docs/01_feature/DIMZIP_FINAL_PRD.md)입니다. [개발 계획·남은 출시 게이트](docs/00_project/working_history/2026-11-17-prd-plan.md)에 요구사항별 현재 범위를 기록합니다.

탐색기 다중 선택 입력은 실행 파일 뒤에 다음 인자를 전달하는 방식으로 구성합니다. 모든 입력은 새 압축 화면에서 설정을 확인한 뒤 생성합니다.

    .\Dimzip.exe --create "D:\문서\보고서.docx" "D:\사진" "D:\작업\빈 폴더"

설치 정의에는 선택적인 탐색기 보내기 메뉴 항목이 있습니다. Windows 11 새 우클릭 메뉴 셸 확장과 Store/MSIX 통합은 별도 구현·검증 대상입니다.
