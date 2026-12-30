# DIMZip 로고와 압축 파일 아이콘

[화면 목차](../README.md) · [화면 명세](../../01_feature/DIMZIP_SCREEN_SPEC.md)

<img src="MainMark.png" width="96" alt="딤집의 파란 두 겹 로고">

0.1.40부터 밝은 파란 윗면과 진한 파란 아랫면 사이에 투명한 간격을 둔 두 겹 로고를 사용한다. 제목 표시줄과 확인 창에는 [로고 PNG](MainMark.png)를, Windows 실행 파일과 설치 프로그램에는 [앱 아이콘 ICO](Dimzip.ico)를 사용한다.

## 확장자별 아이콘

파일 형식은 두 면의 색과 오른쪽 아래 짙은 배지의 흰 글자로 구분한다. 16px에서는 글자가 잘리지 않도록 배지를 아래쪽 전체 너비로 표시한다. 아래는 64, 32, 24, 16px 순서의 미리보기다.

![DIMZip 앱과 파일 형식 11종의 크기별 비교](archive-icons.png)

| 미리보기 | 확장자 | 파일 |
|---|---|---|
| <img src="zip.png" width="36" alt="ZIP"> | `.zip` | [PNG](zip.png) · [ICO](zip.ico) |
| <img src="7z.png" width="36" alt="7Z"> | `.7z` | [PNG](7z.png) · [ICO](7z.ico) |
| <img src="dimz.png" width="36" alt="DIMZ"> | `.dimz` | [PNG](dimz.png) · [ICO](dimz.ico) |
| <img src="rar.png" width="36" alt="RAR"> | `.rar` | [PNG](rar.png) · [ICO](rar.ico) |
| <img src="tar.png" width="36" alt="TAR"> | `.tar` | [PNG](tar.png) · [ICO](tar.ico) |
| <img src="tgz.png" width="36" alt="TGZ"> | `.tgz` | [PNG](tgz.png) · [ICO](tgz.ico) |
| <img src="gz.png" width="36" alt="GZ"> | `.gz` | [PNG](gz.png) · [ICO](gz.ico) |
| <img src="bz2.png" width="36" alt="BZ2"> | `.bz2` | [PNG](bz2.png) · [ICO](bz2.ico) |
| <img src="xz.png" width="36" alt="XZ"> | `.xz` | [PNG](xz.png) · [ICO](xz.ico) |
| <img src="zst.png" width="36" alt="ZST"> | `.zst` | [PNG](zst.png) · [ICO](zst.ico) |
| <img src="zstd.png" width="36" alt="ZSTD"> | `.zstd` | [PNG](zstd.png) · [ICO](zstd.ico) |

PNG는 256×256px이며 ICO에는 16, 24, 32, 48, 64, 128, 256px 이미지가 들어 있다. 16px 글자는 작은 목록에서도 읽을 수 있도록 픽셀 단위로 그렸다.

## 적용 위치

EXE 설치본의 **설정 → 확장자 선택 → 압축 해제 확장자**에서 형식을 선택하고 **적용**을 누른다. 딤집에 연결된 형식은 선택하면 확장자 아이콘을, 해제하면 기본 앱 로고를 표시한다. 다른 프로그램에 연결된 형식은 Windows 기본 앱 설정에서 딤집을 선택해야 한다.

## 원본과 갱신

[아이콘 생성 스크립트](../../../tools/New-ArchiveIcons.ps1)는 [앱 리소스](../../../src/Dimzip.Desktop/Assets/)와 [설치용 아이콘](../../../installer/icons/)을 생성한다. 디자인 변경 시 이 폴더의 PNG, ICO와 크기별 미리보기도 함께 갱신한다. 확장자별 PNG는 해당 ICO의 256px 프레임을 그대로 추출한 파일이다.
