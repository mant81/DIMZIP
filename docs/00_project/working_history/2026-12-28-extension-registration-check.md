# 압축 확장자 등록 확인

- 설치 정의에는 ZIP, 7Z, DIMZ, RAR, TAR, TGZ, GZ, BZ2, XZ, ZST, ZSTD 11개 형식의 `RegisteredApplications`, `FileAssociations`, `OpenWithProgids`, ProgID, 열기 명령이 있다. `.7z` 등록 항목은 설치 스크립트에 포함되어 있다.
- 처음 검사할 때 DIMZIP 설치 항목, ProgID, 탐색기 핸들러가 없었다. `.zip`과 `.7z`의 Windows `UserChoice`는 Bandizip이었다. 워크스페이스에서 빌드한 실행 파일만으로는 Windows 파일 연결 등록이 이루어지지 않는 상태였다.
- 0.1.41 설치 파일을 생성·설치했다. 이후 `RegisteredApplications`에 11개 형식이 등록됐고, `.7z\OpenWithProgids`에 `DIMZIP.Archive.7z` 및 해당 열기 명령이 생긴 것을 확인했다. 기본 앱 `UserChoice`는 바꾸지 않아 `.7z` 기본 앱은 여전히 Bandizip이다.

## 검증

- WPF 검사 217개, 아카이브 안전성 검사 301개, 앱 패키지 23개 파일 SHA-256 검증을 통과했다.
- `release/setup/dimzip_inst_x64_0.1.41.exe`의 SHA-256은 `049a596d01fee24b1bc2c86a28b320aed9aa961a7243c1030dd0815dc2878c57`이다.
- 설치 후 레지스트리 등록은 확인했다. Windows 기본 앱 전환과 탐색기에서 아이콘이 바뀌는 동작은 실행하지 않았다.

## 적용 흐름 보완

- 설정의 `적용`은 아이콘 선택을 저장하지만, 현재 Windows 기본 앱이 DIMZIP이 아니면 탐색기 아이콘은 즉시 바뀌지 않는다. 적용 후 선택한 형식 중 기본 앱 연결이 빠진 형식이 있으면 DIMZIP의 Windows 기본 앱 설정 페이지를 자동으로 연다.
- 설치본에서 `적용`하면 Windows 설정으로 이동하도록 갱신했다. Windows가 요구하는 기본 앱 선택은 사용자가 직접 해야 한다. 기본 앱 연결을 코드로 강제 변경하지 않는다.
- WPF 검사 225개, 아카이브 안전성 검사 301개, 0.1.41 앱·설치 패키지 검증을 통과했다. 설치된 앱도 갱신했다.
