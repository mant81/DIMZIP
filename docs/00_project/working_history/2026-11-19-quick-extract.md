# 압축 풀기 화면 개선

2026-11-19. 상단에 `빠른 풀기`를 추가했다. 전체 아카이브를 압축 파일 옆의 같은 이름을 가진 폴더에 풀고 완료 경로를 상태 표시줄에 표시한다. 원하는 위치는 기존 `압축 풀기`에서 지정할 수 있다. [알집 압축 풀기 도움말](https://secure.altools.co.kr/Support/FaqView.aspx?cate=1&idx=803&key=&menu=altools&product=alzip&subCate=0) · [반디집 압축 풀기 도움말](https://kr.bandisoft.com/bandizip/help/how-to-unzip/) · [DIMZIP 화면 명세](../../01_feature/DIMZIP_SCREEN_SPEC.md)

기존 파일·폴더 이름과 겹치면 `(2)`, `(3)` 순으로 다음 이름을 찾는다. 해제 파일의 CRC 및 SHA-256 확인을 마친 뒤 임시 폴더 전체를 최종 위치로 이동한다. 검사 중 같은 이름이 먼저 생성되면 오류를 표시하고 기존 내용을 보존한다.

`build-exe.cmd`로 `release/app/Dimzip.exe`를 생성했다. Release 빌드 경고 및 오류 0건, Core 102개, WPF 41개, 배포 패키지 SHA-256 검사가 통과했다. WPF는 760픽셀 창의 버튼 접근, 실제 전체 해제 및 경로 표시, 기존 폴더·파일·원본 보존을 확인했다. Core는 최종 이동 직전 대상 폴더가 생기는 상황을 재현했다. 검증 범위는 Windows 개발 환경이며 설치 및 탐색기 메뉴 연동 검증은 포함되지 않았다.
