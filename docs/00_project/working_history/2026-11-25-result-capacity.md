# 압축 해제 결과 정보와 압축 완료 창 원복

압축 완료 창에 추가했던 결과 요약과 카드를 사용자 요청에 따라 제거하고 기존 완료 표시로 되돌렸다. 압축 풀기 완료 영역에는 원본 확장자, 실제 해제 시간, 압축 파일 용량, 해제된 항목의 원본 크기 합계, 항목 수를 표시한다. 선택 항목만 풀면 선택 범위만 합산한다.

압축 풀기 결과에 엔진의 현재 작업 한도인 원본·해제 데이터 전체 64 GiB, 단일 파일 16 GiB, 항목 100,000개를 표시한다. 이는 `ArchiveService.Limits`에서 읽은 처리 제한이다. 저장 공간, 파일 시스템, 포맷 구조에 따른 실제 가능 크기를 보장하는 수치는 아니다.

압축 I/O 로직은 변경하지 않았다. 압축 완료 창은 제목·검증 안내·확인·압축 파일 열기 버튼만 표시한다. `dotnet build Dimzip.sln -c Release --no-restore`는 경고·오류 없이 통과했고, `dotnet run --project tests/Dimzip.Desktop.Smoke -c Release --no-restore -- artifacts/result-capacity-smoke.png`에서 132개 화면 검사가 통과했다.

`scripts/harness-intake.mjs verify --orchestrator dimzip-dev`는 스크립트 파일이 없어 실행할 수 없었다.
