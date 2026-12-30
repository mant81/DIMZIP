# DIMZIP 오픈소스 구성 요소

기준일은 2026-12-30다. `src`의 프로젝트 참조, [packages.xml](../../build/packages.xml)의 고정 패키지 목록, 패키지 메타데이터와 net481 빌드를 기준으로 정리했다.

## 앱 의존성

| 구성 요소 | 버전 | 용도 | 라이선스 및 근거 |
|---|---|---|---|
| SharpCompress | 0.50.11 | 7Z 생성·읽기, TAR 항목 읽기, DIMZ의 Zstandard 압축·해제 | 패키지 메타데이터에 MIT 명시. [해당 버전 라이선스](https://github.com/adamhathcock/sharpcompress/blob/0.50.11/LICENSE.txt) · [프로젝트](https://github.com/adamhathcock/sharpcompress) |
| .NET Framework 및 WPF | 4.8.1 | Windows 제공 실행 환경·화면·ZIP 처리 | 앱에 런타임을 동봉하지 않음 |
| SharpZipLib | 1.4.2 | TAR 생성과 구조 검사, ZIP·TAR.GZ의 "높게" 압축 | MIT, SharpZipLib-LICENSE.txt |
| BouncyCastle.Cryptography | 2.6.2 | DIMZ 암호화와 키 형식 호환 | BouncyCastle-LICENSE.txt |
| System.Text.Json 및 전이 참조 | 프로젝트와 복원 결과 참조 | JSON 직렬화 | .NET 라이브러리 고지 |
| PolySharp | 1.15.0 | 컴파일 시 호환 코드 생성 | 빌드 전용 |
| Microsoft.Net.Compilers.Toolset | 5.0.0 | .NET Framework에서 실행되는 C# 컴파일러 | 빌드 전용 |
| Microsoft.NETFramework.ReferenceAssemblies.net481 | 1.0.3 | .NET Framework 4.8.1 참조 어셈블리 | 빌드 전용 |

## 배포와 확인 사항

- 앱 출력과 게시 폴더에는 SharpCompress 0.50.11 라이선스, WPF 소스 라이선스, 설치된 .NET 배포 라이선스 및 제3자 고지 파일을 복사한다. 앱의 `?` → `오픈소스 정보`에서 각 전문을 열 수 있다. 라이브러리 버전을 바꿀 때 배포 라이선스와 제3자 고지를 다시 대조한다.
- 라이브러리가 제공하는 모든 압축 형식이 DIMZIP에 연결된 것은 아니다. 실제 지원 범위는 [프로젝트 README](../../README.md)를 따른다.
- Inno Setup은 설치 파일을 만들 때 별도로 사용하는 빌드 도구이며 앱의 NuGet 의존성이 아니다. Windows `tar.exe`는 교차 검증 도구로 사용했다.
