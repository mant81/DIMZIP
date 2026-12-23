# DIMZIP 0.1.5 설치 용량 개선

기본 Windows x64 배포는 앱과 .NET 관리 어셈블리를 압축해 `Dimzip.exe`에 묶는다. WPF 네이티브 DLL과 탐색기 메뉴 DLL은 배포 폴더에 둔다. 별도 .NET 설치 없이 실행할 수 있으며, 관리 어셈블리는 메모리에서 해제한다. [Microsoft .NET 단일 파일 배포](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)

| 항목 | 0.1.4 | 0.1.5 |
|---|---:|---:|
| 설치할 앱 파일 | 141,705,496바이트 | 67,795,620바이트 |
| 앱 파일 수 | 263개 | 12개 |
| 다운로드용 EXE 설치 파일 | 46,680,791바이트 | 57,147,380바이트 |
| 다운로드용 MSI 설치 파일 | 50,363,870바이트 | 55,922,688바이트 |

앱 파일 기준으로 73,909,876바이트(52.2%)를 줄였다. 설치 제거 프로그램과 Windows Installer 캐시는 표의 앱 파일 용량에서 제외했다. 다운로드용 설치 파일은 커졌다. 빠른 압축 풀기 표본에서 프로세스 전용 메모리는 0.1.4 약 70MiB, 0.1.5 약 129MiB였다.

0.1.4 이하 EXE 설치본은 Windows 설정에서 제거한 뒤 0.1.5를 설치해야 이전 런타임 파일이 차지한 공간을 회수할 수 있다. MSI는 설치 트랜잭션 안에서 이전 버전을 제거하도록 구성했다.

## 검증

- `build-installer.ps1 -DistributionDirectory app-candidate`로 Release 빌드, Core 아카이브 검사, WPF 검사 187개와 EXE 설치 파일 생성을 완료했다. 빌드 경고와 오류는 없었다. 검증에는 손상된 압축, 자원 제한, 취소 및 부분 해제 실패 시 원본 보존이 포함됐다.
- `tools/Test-PackageIntegrity.ps1 -AppDirectory release/app-candidate`에서 파일별 SHA-256과 같은 크기의 손상, 실행 파일 누락, WPF 네이티브 DLL 누락, 목록 외 파일의 탐지를 확인했다.
- 최종 `release/app-candidate/Dimzip.exe`로 ZIP과 7Z를 생성한 뒤 모두 다시 해제했다. 한글 파일명, 하위 파일, 빈 폴더와 SHA-256이 원본과 일치했으며 원본 파일과 압축 파일을 확인했다. .NET 검색 경로를 존재하지 않는 폴더로 지정해 실행했고 디스크에 번들 추출 캐시가 생성되지 않았다.
- `build-msi.ps1`로 MSI를 컴파일하고 WiX 데이터베이스 검증을 통과했다. MSI에서 설치 대상 12개 파일을 모두 해제해 상대 경로, 크기와 SHA-256을 게시 폴더와 대조했다. EXE와 MSI 설치 파일의 SHA-256이 각각의 `.sha256` 파일과 일치했다.
- 현재 Windows 계정에 실제 설치·제거·업그레이드는 실행하지 않았다. 하네스 결선 확인 스크립트 `scripts/harness-intake.mjs`가 작업 폴더에 없었고, 대체 검증기는 `docs/01_feature/README.md`의 기존 `page.png` 링크 누락을 보고했다.
