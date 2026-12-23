# ASnapdo 참조 빌드 기반

사용자가 지정한 `D:\ai\ASnapdo`의 `build-exe.cmd`, `build-installer.ps1`, `installer/DIMPIK.iss`, csproj, global.json을 참조했다. ASnapdo 소스와 설정은 변경하지 않았다.

## 적용 구조

| 항목 | DIMZIP 구현 |
|---|---|
| SDK | global.json: .NET 10.0.403, latestFeature, 시험판 제외 |
| 버전 | Desktop csproj의 Version=0.1.0 한 곳에서 관리 |
| 개발 빌드 | build.cmd → scripts/build.ps1 → artifacts/Dimzip |
| 배포 빌드 | build-exe.cmd → scripts/build.ps1 -Distribution → release/app |
| 설치 빌드 | build-installer.ps1 → build-exe.cmd → 패키지 검증 → Inno Setup |
| 배포 방식 | Windows x64 self-contained, 런타임 포함, 단일 파일·트리밍 사용 안 함 |
| 설치 산출물 | release/setup/dimzip_inst_x64_0.1.0.exe 및 .exe.sha256 |
| 패키지 검증 | tools/Test-Package.ps1, 버전·런타임 파일·includedFrameworks·전체 SHA-256·미등록 파일 검사 |
| 문서 | 루트 README → docs/README → 이 결과서, tools/README에 컴파일러 안내 |

DIMZIP은 WPF 앱이므로 ASnapdo의 네이티브 트레이 실행기·C++ 빌드·로그인 자동 실행은 가져오지 않았다. 회사명·라이선스·기존 앱 마이그레이션 코드도 복제하지 않았다. 외부 GitHub 배포는 수행하지 않았다.

배포 대상 앱이 실행 중이면 파일 잠금으로 `release/app` 승격이 실패할 수 있다. `scripts/build.ps1 -Distribution -DistributionDirectory app-candidate`로 앱을 종료하지 않고 별도 패키지를 빌드·검증할 수 있으며, 이 디렉터리를 즉시 실행하거나 앱 종료 후 `app`으로 승격한다.

## 빌드 순서와 실패 처리

배포 빌드는 솔루션 복원·Release 빌드 → ZIP 안전성 65개 → 실제 파일 WPF 24개 → 런타임 포함 publish → 패키지 검증 순서다. 필수 단계 실패는 종료 코드로 전달하며 다음 단계로 진행하지 않는다.

개발용과 배포용 출력 모두 새 임시 폴더에 작성하고 검증한 뒤 기존 출력 폴더를 교체한다. 디렉터리 교체 실패 시 이전 출력을 복원한다. 생성 경로가 프로젝트 출력 폴더 안인지 확인하며 링크 경로는 자동 정리를 거부한다. 재시도할 때 이전 DLL이 섞이지 않도록 빈 폴더에서 publish한다.

동일 프로젝트의 빌드와 설치 패키징은 `artifacts/.build.lock`의 배타 파일 잠금으로 직렬화한다. 설치 빌드는 자식 앱 빌드 종료 후 잠금을 획득하고 패키지 검사·설치 컴파일까지 유지한다. 이전 출력 또는 잠금 파일의 존재만으로 성공을 판단하지 않는다.

## 실행

```powershell
.\build-exe.cmd
powershell -NoProfile -ExecutionPolicy Bypass -File build-installer.ps1 -Compiler D:\ai\ASnapdo\tools\vendor\InnoSetup\ISCC.exe
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-Package.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-PackageIntegrity.ps1
```

이 환경에서는 ASnapdo에 이미 있는 Inno Setup 컴파일러를 경로 인수로 사용한다. DIMZIP 스크립트에 해당 프로젝트 경로를 하드코딩하지 않았으며, 별도로 설치한 Inno Setup 6 또는 DIMZIP_ISCC 환경 변수도 지원한다.

## 확인한 결과

- Release 솔루션 빌드: 경고 0개·오류 0개.
- ZIP 안전성 65개 및 실제 파일 WPF 동작 24개 통과.
- 런타임 포함 publish: 256개 파일의 해시·누락·버전 검증 통과.
- 패키지 복사본 검증: 같은 크기 데이터 변조, coreclr.dll 누락, 목록 외 추가 파일을 모두 거부. 원본 패키지 재검증 통과.
- 설치 버전 확인에서 Inno Setup의 ProductVersion 뒤 공백을 발견해 Trim 후 비교하도록 수정.
- 수정 후 전체 설치 빌드 성공: `dimzip_inst_x64_0.1.0.exe`, 45,558,936 bytes, ProductVersion 0.1.0. SHA-256 동반 파일과 실제 해시 일치.
- 설치 파일 SHA-256: `588bc78ac7fbb4f9c71576e63ca03208e62c8c2d1da2e53bd880ee1ad73f5711`.
- 기존 `build.cmd`도 새 임시 출력 경로로 성공: framework-dependent 7개 파일 해시 검사 통과.
- 다른 프로세스가 빌드 잠금을 가진 상황에서 빌드가 복원·출력 변경 전에 실패하는 것을 확인했다.
- 문서 링크·양쪽 런타임 하네스 파일 일치 검사 통과.

## 설치 및 지원 범위

설치 대상은 `%LOCALAPPDATA%\Programs\DIMZIP`이며 현재 사용자 기준이다. 시작 메뉴와 선택적인 바탕 화면 바로가기를 생성한다. 설치 파일 빌드는 실제 설치·제거를 수행하지 않는다. 설치/제거 및 런타임 미설치 Windows PC에서의 별도 실행 시험은 아직 수행하지 않았다.

배포 폴더에는 런타임 DLL이 포함되므로 EXE만 단독 복사하면 안 된다. 설치 파일 또는 release/app 폴더 전체를 전달해야 한다. 설치 파일은 서명하지 않은 개발 빌드이며 SHA-256은 파일 일치 확인용으로 게시자 인증을 대신하지 않는다. 실제 압축 지원 범위는 기존 ZIP과 같고 샘플 파일을 앱에 추가하지 않았다.

## 다음 단계 참조

- [문서 목차](../../README.md)
- [빌드 도구](../../../tools/README.md)
- [무결성 정책](../../10_test/working_history/2026-11-13-integrity.md)
- [실제 파일 기반 화면 검증](../../10_test/working_history/2026-11-13-real-startup.md)
