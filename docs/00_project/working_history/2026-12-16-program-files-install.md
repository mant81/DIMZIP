# 64비트 Program Files 설치

DIMZip 0.1.9의 EXE와 MSI는 관리자 권한으로 Windows의 64비트 Program Files 폴더 아래 `DimZip`에 설치한다. 기본 Windows 구성에서 경로는 `C:\Program Files\DimZip`이다.

0.1.8 이하 사용자별 설치본을 제거한 뒤 새 설치 파일을 실행한다. EXE와 MSI를 전환할 때도 먼저 기존 패키지를 제거한다. 설치 프로그램은 확인 가능한 기존 패키지 등록을 감지하면 안내를 표시한다. 사용자 설정과 복구 키는 계속 사용자 프로필에 보관한다.

탐색기 메뉴는 사용자 계정별로 등록한다. EXE에 다른 관리자 계정의 자격 증명을 입력하면 해당 관리자 계정에 탐색기 메뉴와 선택한 보내기 항목이 등록될 수 있다.

## 검증

- Release 빌드, 아카이브 안전성 검사 280개, 데스크톱 검사 193개, 0.1.9 셸 DLL의 Win32 메뉴 검사 43개가 통과했다.
- `build-installer.ps1`과 `build-msi.ps1 -AppDirectory release/app-installer`로 0.1.9 EXE와 MSI를 생성했다. WiX MSI 유효성 검사와 두 설치 파일의 SHA-256 대조를 통과했다.
- Windows Installer에서 MSI의 시스템 전체 설치 경로가 `C:\Program Files\DimZip`으로 계산되는 것을 확인했다. 새 설치 시 기존 시스템 EXE, 사용자별 EXE, 사용자별 MSI를 감지한 각 조건에서 설치가 차단되는지 평가했다. 실제 설치·제거는 수행하지 않았다.
- 하네스 결선을 확인했다. 전체 문서 링크 검사에서는 기존 `docs/01_feature/README.md`의 `page.png` 링크가 누락된 파일을 가리켜 실패했다.
