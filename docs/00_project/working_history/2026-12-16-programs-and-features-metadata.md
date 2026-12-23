# 프로그램 제거 또는 변경의 이름과 게시자

딤집 0.1.12부터 EXE와 MSI 설치 시 Windows의 프로그램 제거 또는 변경 목록에 `딤집 v0.1.12`를 이름으로, `AAStudio.kr`을 게시자로 등록한다. 이름에 붙는 버전은 설치 파일을 빌드할 때 사용하는 프로젝트 버전으로 채운다.

EXE는 Inno Setup의 `UninstallDisplayName`과 `AppPublisher`를 지정한다. MSI는 Windows Installer가 같은 열에 사용하는 `ProductName`과 `Manufacturer`를 지정한다. [Windows Installer의 제거 목록 속성](https://learn.microsoft.com/en-us/windows/win32/msi/uninstall-registry-key)

## 검증

- 0.1.12 EXE와 MSI를 생성하고 SHA-256을 대조했다. 아카이브 안전성 검사 280개, 데스크톱 검사 193개, WiX MSI 유효성 검사를 통과했다.
- EXE의 게시자 리소스와 Inno Setup의 버전 표시 설정을 확인했다. MSI에서 `ProductName=딤집 v0.1.12`, `Manufacturer=AAStudio.kr` 및 기존 업그레이드 식별자를 확인했다. 실제 설치는 실행하지 않았다.

## 제거 목록 아이콘

0.1.12 MSI로 설치한 항목에서 `DisplayIcon` 값이 비어 있어 Windows 기본 아이콘이 표시됐다. 0.1.13 MSI는 `ARPPRODUCTICON`을 기존 앱 아이콘에 연결해 프로그램 제거 또는 변경 목록에도 딤집 아이콘을 등록한다. [Windows Installer의 제품 아이콘 속성](https://learn.microsoft.com/en-us/windows/win32/msi/arpproducticon)

0.1.13 EXE와 MSI의 빌드 및 SHA-256 검증을 완료했다. MSI에서 제품 아이콘 참조, 아이콘 데이터, `딤집 v0.1.13`, `AAStudio.kr`, `딤집\딤집.lnk`를 확인했다. 실제 제어판 표시는 설치 후 확인이 필요하다.
