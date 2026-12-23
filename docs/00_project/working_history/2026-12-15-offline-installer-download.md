# DIMZIP 오프라인 설치 파일 다운로드 크기 개선

Windows x64 EXE 설치 파일에 .NET 런타임을 포함합니다. 앱과 런타임을 묶은 실행 파일 내부의 압축을 생략하고, Inno Setup에서 전체 설치 파일을 솔리드 LZMA2 `ultra64`로 압축했습니다. WPF와 .NET 구성 요소는 그대로 포함했습니다. [Inno Setup 압축 옵션](https://jrsoftware.org/inno-setup/documentation/topic_setup_compression.htm) · [Microsoft WPF 트리밍 제약](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities)

| 항목 | 기존 0.1.5 | 현재 0.1.5 |
|---|---:|---:|
| 다운로드용 EXE 설치 파일 | 57,147,380바이트 | 44,092,353바이트 |
| 설치 대상 앱 파일 | 67,795,620바이트 | 134,754,943바이트 |

다운로드는 13,055,027바이트(22.8%) 줄었습니다. 20MB 목표는 달성하지 못했습니다. 설치 대상 앱 파일 크기는 매니페스트를 포함하고 제거 프로그램과 Windows Installer 캐시를 제외합니다. 런타임을 개별 DLL로 게시한 비교용 오프라인 설치 파일은 45,880,084바이트였습니다.

`build-installer.ps1`의 기본 게시 폴더는 `release/app-installer`입니다. 결과는 `release/setup/dimzip_inst_x64_0.1.5.exe`이며 SHA-256은 `C5BBA39B9936313427E36441ADEBFB4D7939CB484F7EC38D49A39250FF2B54AA`입니다. 일반 `build-exe.cmd` 게시 경로와 MSI의 기본 게시 경로는 기존 설정을 사용합니다.

## 검증

- Release 빌드에 경고와 오류가 없었으며, Core 아카이브 안전성 검사 280개와 WPF 검사 187개를 통과했습니다.
- 최종 EXE의 SHA-256이 `.sha256`에 기록된 값과 일치했습니다. 설치 파일을 전체 해제해 빌드 매니페스트와 게시 파일 11개의 SHA-256을 대조했습니다. 패키지 검증기는 같은 크기의 손상, 실행 파일과 WPF DLL 누락, 목록 외 파일을 모두 거부했습니다.
- 일반 런타임 검색 경로를 비어 있는 폴더로 지정하고, 설치 파일에서 풀어낸 실행 파일이 내장 호스트를 사용했음을 .NET 호스트 로그에서 확인했습니다. 해당 실행 파일로 ZIP과 7Z를 만들어 전체 재해제했고, 한글 경로와 빈 폴더, 파일·폴더 목록, SHA-256이 원본과 일치했습니다. 테스트 후 원본과 생성한 아카이브도 그대로 보존됐습니다.
- 현재 사용자 계정에서 실제 설치·업그레이드·제거는 실행하지 않았습니다.
