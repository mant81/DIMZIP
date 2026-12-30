# DIMZip 0.1.43 탐색기 메뉴 제거

제거를 시작하면 DIMZip의 버전별 메뉴 DLL을 가리키는 COM 등록과 두 탐색기 메뉴 연결을 먼저 해제한다. `SHChangeNotify`로 연결 변경을 알린 뒤 Inno Setup이 설치 파일을 삭제한다. 등록 해제는 제거 확인을 마친 뒤 파일을 삭제하기 전에 실행한다.

탐색기가 메뉴 DLL을 사용 중이면 Inno Setup이 해당 DLL 삭제를 재부팅 시점으로 예약하고 재시작 필요를 안내한다. 설치 폴더에 남은 이전 버전 DLL은 `DimzipMenu-<숫자 버전>.dll` 이름의 일반 파일만 검사한다. 즉시 삭제할 수 없는 파일만 재부팅 때 삭제한다.

0.1.43 설치본부터 적용된다. 이전 버전의 제거 프로그램에는 소급 적용되지 않는다.

Release 빌드에서 압축 안전성 301개와 데스크톱 스모크 검사 225개를 통과했다. 0.1.43 배포 파일 23개의 버전과 SHA-256을 확인했다. `release/setup/dimzip_inst_x64_0.1.43.exe`와 SHA-256 확인 파일을 생성했다. 사용자 설치본에서 실제 제거와 재부팅은 실행하지 않았다.

[Inno Setup 제거 이벤트 예제](https://github.com/jrsoftware/issrc/blob/main/Examples/UninstallCodeExample1.iss) · [메뉴 DLL 재부팅 삭제 옵션](https://jrsoftware.org/inno-setup/documentation/topic_filessection.htm#uninsrestartdelete)
