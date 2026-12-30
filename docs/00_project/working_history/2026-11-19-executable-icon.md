# 실행 파일 아이콘 적용

일자: 2026-11-19.

## 변경

- DIMZip의 기존 파랑 입체 상자와 흰 지퍼 DrawingImage를 바탕으로 16·24·32·48·64·128·256px PNG 프레임을 담은 Windows ICO를 만들었다.
- `ApplicationIcon`으로 컴파일된 EXE에 아이콘을 포함하고, 동일한 ICO를 WPF 메인 창/작업표시줄에도 지정했다.
- `tools/New-DimzipIcon.ps1`로 `src/Dimzip.Desktop/Assets/Dimzip.ico`를 재생성할 수 있다.

## 확인 및 한계

- 256px 프레임을 PNG로 추출해 시각 확인했다.
- `dotnet build src/Dimzip.Desktop/Dimzip.Desktop.csproj --no-restore -c Release -p:OutDir=artifacts/Dimzip-icon-validation/`: 경고 0개, 오류 0개. 별도 검증 경로에 `Dimzip.exe`가 생성됐다.
- Windows 아이콘 추출 API로 빌드한 EXE의 내장 아이콘을 확인했다. 기존 `artifacts/Dimzip` 배포 폴더에는 손대지 않았다. 실제 Windows Explorer/작업표시줄 표시 확인은 수행하지 않았다.
- 앱 테스트는 추가하거나 실행하지 않았다.

[프로젝트 목차](../README.md) · [전체 문서 목차](../../README.md)
