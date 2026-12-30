# 설치 폴더 표기 통일

- EXE의 DefaultDirName과 MSI의 INSTALLFOLDER를 `DIMZip`으로 통일했다. 기본 경로는 `C:\Program Files\DIMZip`이다.
- 루트 README와 tools/README의 설치 경로 안내도 수정했다.
- build-installer.ps1을 프로젝트 내 Inno Setup 컴파일러로 실행했다. 압축 안전성 407개, WPF 255개 검사와 배포 파일 SHA-256 검증을 통과했다.
- 산출물: `release/setup/dimzip_inst_x64_0.1.57.exe` 및 `.sha256`.
- 실제 설치와 MSI 빌드는 실행하지 않았다. 기존 설치 경로 재사용 및 기존 폴더 대소문자 변경은 검증하지 않았다.
- 설치 프로그램은 한국어·영어를 지원한다. 앱 화면은 한국어 고정이다.
