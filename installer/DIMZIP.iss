; Version comes only from Dimzip.Desktop.csproj through build-installer.ps1.
#ifndef AppVersion
  #error AppVersion is required. Run build-installer.ps1.
#endif
#ifndef AppSource
  #error AppSource is required. Run build-installer.ps1.
#endif
#ifndef SetupOutput
  #error SetupOutput is required. Run build-installer.ps1.
#endif

[Setup]
AppId={{A34DF07D-5CD0-47A1-BF93-81670BBE7354}
AppName=딤집
AppVersion={#AppVersion}
AppPublisher=AAStudio.kr
UninstallDisplayName=딤집 v{#AppVersion}
VersionInfoDescription=딤집 설치 프로그램
VersionInfoProductName=딤집
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
DefaultDirName={autopf}\DimZip
DefaultGroupName=딤집
DisableProgramGroupPage=yes
UsePreviousGroup=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#SetupOutput}
OutputBaseFilename=dimzip_inst_x64_{#AppVersion}
UninstallDisplayIcon={app}\Dimzip.exe
Compression=lzma2/ultra64
LZMANumBlockThreads=1
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
korean.FrameworkRequired=딤집을 실행하려면 .NET Framework 4.8.1 이상이 필요합니다.
english.FrameworkRequired=DIMZIP requires .NET Framework 4.8.1 or later.
korean.OtherInstall=Windows 설정의 설치된 앱에서 기존 딤집 설치를 제거한 후 다시 실행하세요.
english.OtherInstall=Uninstall the existing 딤집 installation in Windows Settings, then run Setup again.

[Tasks]
Name: "desktopicon"; Description: "바탕 화면 바로가기 만들기"; Flags: unchecked

Name: "sendto"; Description: "탐색기 보내기 메뉴에 DIMZIP으로 압축하기 추가"; Flags: unchecked

Name: "contextmenu"; Description: "탐색기 우클릭에 DIMZIP 메뉴 추가"

[InstallDelete]
; Obsolete native files from the self-contained WPF distribution.
Type: files; Name: "{app}\D3DCompiler_47_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\PenImc_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\PresentationNative_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\vcruntime140_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\wpfgfx_cor3.dll"; Check: HasOldRuntime

[Files]
Source: "{#AppSource}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\딤집"; Filename: "{app}\Dimzip.exe"
Name: "{autodesktop}\DIMZIP"; Filename: "{app}\Dimzip.exe"; Tasks: desktopicon

Name: "{usersendto}\DIMZIP으로 압축하기"; Filename: "{app}\Dimzip.exe"; Parameters: "--create"; Tasks: sendto

[Registry]
; Remove only the flat DIMZIP verbs registered by the old EXE and MSI installers.
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.CompressZip"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.Compress7z"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.Msi.CompressZip"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.Msi.Compress7z"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DIMZIP.CompressZip"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DIMZIP.Compress7z"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DIMZIP.Msi.CompressZip"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DIMZIP.Msi.Compress7z"; Flags: deletekey

Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.zip\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.zip\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.7z\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.7z\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.dimz\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.dimz\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.tar\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.tar\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.tgz\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.tgz\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.rar\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.rar\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.gz\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.gz\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.bz2\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.bz2\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.xz\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.xz\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.zst\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.zst\shell\DIMZIP.Msi.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.zstd\shell\DIMZIP.Extract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.zstd\shell\DIMZIP.Msi.Extract"; Flags: deletekey

; Remove earlier cascades and standalone extract verbs. Prefer the EXE integration when both installers are present.
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.Msi.Menu"; Flags: deletekey; Tasks: (contextmenu)
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.Menu"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DIMZIP.Msi.Menu"; Flags: deletekey; Tasks: (contextmenu)
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DIMZIP.Menu"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\DIMZIP.Msi"; Flags: deletekey; Tasks: (contextmenu)
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shellex\ContextMenuHandlers\DIMZIP.Msi"; Flags: deletekey; Tasks: (contextmenu)
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.Msi.QuickExtract"; Flags: deletekey; Tasks: (contextmenu)
Root: HKCU; Subkey: "Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\DIMZIP"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shellex\ContextMenuHandlers\DIMZIP"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\DIMZIP.QuickExtract"; Flags: deletekey
Root: HKCU; Subkey: "Software\Classes\CLSID\{{0D016753-8D22-45C4-94BA-1F239F7F47E5}"; Flags: deletekey

Root: HKCU; Subkey: "Software\Classes\CLSID\{{0D016753-8D22-45C4-94BA-1F239F7F47E5}"; ValueType: string; ValueName: ""; ValueData: "DIMZIP Explorer Menu"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\CLSID\{{0D016753-8D22-45C4-94BA-1F239F7F47E5}\InprocServer32"; ValueType: string; ValueName: ""; ValueData: "{app}\DimzipMenu-{#AppVersion}.dll"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\CLSID\{{0D016753-8D22-45C4-94BA-1F239F7F47E5}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\DIMZIP"; ValueType: string; ValueName: ""; ValueData: "{{0D016753-8D22-45C4-94BA-1F239F7F47E5}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shellex\ContextMenuHandlers\DIMZIP"; ValueType: string; ValueName: ""; ValueData: "{{0D016753-8D22-45C4-94BA-1F239F7F47E5}"; Flags: uninsdeletekey; Tasks: contextmenu

[Code]
var
  HasExistingExeInstall: Boolean;

function HasOldRuntime(): Boolean;
begin
  Result := HasExistingExeInstall;
end;

function InitializeSetup(): Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM32, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release)
    and (Release >= 533320);
  if not Result then
  begin
    SuppressibleMsgBox(CustomMessage('FrameworkRequired'), mbError, MB_OK, IDOK);
    exit;
  end;
  HasExistingExeInstall := RegKeyExists(HKEY_LOCAL_MACHINE,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A34DF07D-5CD0-47A1-BF93-81670BBE7354}_is1');
  Result := not (
    RegKeyExists(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{A34DF07D-5CD0-47A1-BF93-81670BBE7354}_is1') or
    RegValueExists(HKEY_CURRENT_USER, 'Software\DIMZIP\MSI', 'Folders') or
    RegValueExists(HKEY_LOCAL_MACHINE, 'Software\DIMZIP\MSI', 'Folders'));
  if not Result then
    SuppressibleMsgBox(CustomMessage('OtherInstall'), mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  OldGroup: String;
begin
  if (CurStep = ssPostInstall) and HasExistingExeInstall and
    FileExists(ExpandConstant('{group}\딤집.lnk')) then
  begin
    OldGroup := ExpandConstant('{commonprograms}\DIMZIP');
    if DeleteFile(OldGroup + '\DIMZIP.lnk') then
      RemoveDir(OldGroup);
  end;
end;
