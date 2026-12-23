# 설치 프로그램의 한글 제품 이름

0.1.10 EXE 설치 화면과 Windows의 설치된 앱 목록에 제품 이름을 `딤집`으로 표시한다. MSI의 제품 이름에도 같은 표기를 사용한다. 기본 설치 대상은 64비트 Program Files의 `DimZip` 폴더다.

## 검증

- `build-installer.ps1`과 `build-msi.ps1 -AppDirectory release/app-installer`로 0.1.10 EXE와 MSI를 생성했다. 아카이브 안전성 검사 280개, 데스크톱 검사 193개, WiX MSI 유효성 검사를 통과했다.
- EXE 제품명 `딤집`과 파일 설명 `딤집 설치 프로그램`, MSI 제품명 `딤집`과 한국어 언어 속성을 확인했다. 두 설치 파일의 SHA-256을 대조했다. 실제 설치 마법사를 실행하지 않았다.
