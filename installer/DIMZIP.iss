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
AppName={cm:Product}
AppVersion={#AppVersion}
AppPublisher=AAStudio.kr
UninstallDisplayName={cm:Product} {#AppVersion}
AppCopyright=Copyright (c) 2026 AAStudio.kr
VersionInfoCopyright=Copyright (c) 2026 AAStudio.kr
VersionInfoDescription=DIMZip Setup
ShowLanguageDialog=yes
SetupIconFile=..\src\Dimzip.Desktop\Assets\Dimzip.ico
VersionInfoProductName=DIMZip
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
DefaultDirName={autopf}\DIMZip
DefaultGroupName={cm:Product}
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
CloseApplications=no
RestartApplications=no
ChangesAssociations=yes

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"; LicenseFile: "..\LICENSE.txt"
Name: "english"; MessagesFile: "compiler:Default.isl"; LicenseFile: "..\langs\LICENSE.en.txt"

[Messages]
korean.WizardLicense=MIT 오픈소스 라이선스
korean.LicenseLabel=개인 · 기업 · 관공서 모두 무료로 사용할 수 있습니다.
korean.LicenseLabel3=제작사: AAStudio.kr. 아래 MIT 라이선스를 확인한 뒤 동의해 주세요.
english.WizardLicense=MIT Open Source License
english.LicenseLabel=Free for individuals, businesses and public institutions.
english.LicenseLabel3=Publisher: AAStudio.kr. Please read and accept the MIT License below.

[CustomMessages]
korean.IconSettings=DIMZip에서 확장자 선택하기
english.IconSettings=Choose file extensions in DIMZip
korean.ArchiveDescription=압축 파일을 열고 내용을 확인하거나 압축을 풉니다.
english.ArchiveDescription=Open, inspect and extract archives.
korean.Product=DIMZip
english.Product=DIMZip
korean.DesktopShortcut=바탕 화면 바로가기 만들기
english.DesktopShortcut=Create a desktop shortcut
korean.SendToTask=탐색기 보내기 메뉴에 ‘DIMZip으로 압축하기’ 추가
english.SendToTask=Add “Compress with DIMZip” to the File Explorer Send to menu
korean.SendToShortcut=DIMZip으로 압축하기
english.SendToShortcut=Compress with DIMZip
korean.ContextMenu=탐색기 우클릭 메뉴에 DIMZip 추가
english.ContextMenu=Add DIMZip to the File Explorer context menu
korean.FrameworkRequired=DIMZip을 실행하려면 .NET Framework 4.8.1 이상이 필요합니다.
english.FrameworkRequired=DIMZip requires .NET Framework 4.8.1 or later.
korean.OtherInstall=Windows 설정의 설치된 앱에서 기존 DIMZip 설치를 제거한 후 다시 실행하세요.
english.OtherInstall=Uninstall the existing DIMZip installation in Windows Settings, then run Setup again.
korean.CloseDimzipBeforeInstall=DIMZip이 실행 중입니다. 작업을 마치고 모든 DIMZip 창을 닫은 뒤 설치 프로그램을 다시 실행해 주세요.
english.CloseDimzipBeforeInstall=DIMZip is running. Finish your work, close all DIMZip windows, and run Setup again.
korean.CheckDimzipFailed=DIMZip 실행 여부를 확인하지 못했습니다. 모든 DIMZip 창을 닫은 뒤 설치 프로그램을 다시 실행해 주세요.
english.CheckDimzipFailed=Setup could not check whether DIMZip is running. Close all DIMZip windows and run Setup again.
korean.ExplorerMenuLocked=DIMZip의 탐색기 메뉴 파일을 교체할 수 없습니다. 파일 탐색기를 다시 시작한 뒤 설치 프로그램을 다시 실행해 주세요.
english.ExplorerMenuLocked=Setup could not replace the DIMZip menu file. Restart File Explorer, then run Setup again.

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopShortcut}"; Flags: unchecked

Name: "sendto"; Description: "{cm:SendToTask}"; Flags: unchecked

Name: "contextmenu"; Description: "{cm:ContextMenu}"

[InstallDelete]
; Shortcut names changed only in letter case (DIMZIP to DIMZip). Windows keeps the old spelling unless the old item is removed first.
Type: filesandordirs; Name: "{commonprograms}\DIMZIP"
Type: files; Name: "{autodesktop}\DIMZIP.lnk"; Tasks: desktopicon
Type: files; Name: "{usersendto}\DIMZIP으로 압축하기.lnk"; Tasks: sendto
Type: files; Name: "{usersendto}\Compress with DIMZIP.lnk"; Tasks: sendto
; Obsolete native files from the self-contained WPF distribution.
Type: files; Name: "{app}\D3DCompiler_47_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\PenImc_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\PresentationNative_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\vcruntime140_cor3.dll"; Check: HasOldRuntime
Type: files; Name: "{app}\wpfgfx_cor3.dll"; Check: HasOldRuntime

[Files]
Source: "..\src\Dimzip.Desktop\Assets\Dimzip.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
Source: "icons\*.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\langs\LICENSE.en.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#AppSource}\*"; Excludes: "\DimzipMenu-{#AppVersion}.dll"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Explorer can keep this module loaded after the menu registration has been removed.
Source: "{#AppSource}\DimzipMenu-{#AppVersion}.dll"; DestDir: "{app}"; Flags: ignoreversion uninsrestartdelete

[Icons]
Name: "{group}\{cm:Product}"; Filename: "{app}\Dimzip.exe"
Name: "{autodesktop}\DIMZip"; Filename: "{app}\Dimzip.exe"; Tasks: desktopicon

Name: "{usersendto}\{cm:SendToShortcut}"; Filename: "{app}\Dimzip.exe"; Parameters: "--create"; Tasks: sendto

[Run]
Filename: "{app}\Dimzip.exe"; Parameters: "--extension-settings"; Description: "{cm:IconSettings}"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Registry]
; Use a distinct ProgID for every format so Explorer can resolve its icon.
Root: HKLM; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "DIMZIP"; ValueData: "Software\DIMZIP\Capabilities"; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\DIMZIP\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "DIMZip"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\DIMZIP\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "{cm:ArchiveDescription}"
Root: HKLM; Subkey: "Software\DIMZIP\Capabilities"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: """{app}\Dimzip.exe"",0"

Root: HKCU; Subkey: "Software\DIMZIP"; Flags: dontcreatekey uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\DIMZIP\PreviousDefaults"; Flags: dontcreatekey uninsdeletekey

#sub RegisterArchive
  #if !FileExists(SourcePath + "icons\" + Ext + ".ico")
    #error Missing archive icon
  #endif
Root: HKLM; Subkey: "Software\DIMZIP\Capabilities\FileAssociations"; ValueType: string; ValueName: ".{#Ext}"; ValueData: "DIMZIP.Archive.{#Ext}"
Root: HKLM; Subkey: "Software\Classes\.{#Ext}\OpenWithProgids"; ValueType: string; ValueName: "DIMZIP.Archive.{#Ext}"; ValueData: ""; Flags: uninsdeletevalue
Root: HKLM; Subkey: "Software\Classes\DIMZIP.Archive.{#Ext}"; ValueType: string; ValueData: "DIMZip {#UpperCase(Ext)}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Classes\DIMZIP.Archive.{#Ext}\DefaultIcon"; ValueType: string; ValueData: """{app}\Dimzip.exe"",0"
; Uninstall runs these in reverse, so the parent key comes first.
Root: HKCU; Subkey: "Software\Classes\DIMZIP.Archive.{#Ext}"; Flags: dontcreatekey uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\Classes\DIMZIP.Archive.{#Ext}\DefaultIcon"; Flags: dontcreatekey uninsdeletekey
Root: HKLM; Subkey: "Software\Classes\DIMZIP.Archive.{#Ext}\shell\open\command"; ValueType: string; ValueData: """{app}\Dimzip.exe"" ""%1"""
#endsub
#dim Formats[11] {"zip", "7z", "dimz", "rar", "tar", "tgz", "gz", "bz2", "xz", "zst", "zstd"}
#define Index
#define Ext
#for {Index = 0; Index < DimOf(Formats); Index++} Ext = Formats[Index], RegisterArchive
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
Root: HKCU; Subkey: "Software\Classes\CLSID\{{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}"; Flags: deletekey

Root: HKCU; Subkey: "Software\Classes\CLSID\{{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}"; ValueType: string; ValueName: ""; ValueData: "DIMZIP Explorer Menu"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\CLSID\{{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}\InprocServer32"; ValueType: string; ValueName: ""; ValueData: "{app}\DimzipMenu-{#AppVersion}.dll"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\CLSID\{{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Apartment"; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\DIMZIP"; ValueType: string; ValueName: ""; ValueData: "{{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shellex\ContextMenuHandlers\DIMZIP"; ValueType: string; ValueName: ""; ValueData: "{{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}"; Flags: uninsdeletekey; Tasks: contextmenu

[Code]
const
  TH32CS_SNAPPROCESS = $00000002;
  INVALID_HANDLE_VALUE = $FFFFFFFF;
  ERROR_NO_MORE_FILES = 18;
  GENERIC_WRITE = $40000000;
  DELETE_ACCESS = $00010000;
  SHARE_ALL = $00000007;
  OPEN_EXISTING = 3;
  MOVEFILE_DELAY_UNTIL_REBOOT = $00000004;
  FILE_REPARSE_POINT_ATTRIBUTE = $00000400;
  SHCNE_ASSOCCHANGED = $08000000;
  MenuClsid = '{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}';
  MenuClassKey = 'Software\Classes\CLSID\{8E6B7F5B-254E-4869-85F8-5E4A5AAD21E2}';
  MenuFilePrefix = 'DimzipMenu-';
  MenuFileSuffix = '.dll';

type
  { Inno Setup 6 runs as a 32-bit process, including in 64-bit install mode. }
  TProcessEntry32 = record
    Size, Usage, ProcessId, DefaultHeapId, ModuleId, Threads, ParentProcessId: Cardinal;
    BasePriority: Integer;
    Flags: Cardinal;
    ExeFile: array[0..259] of WideChar;
  end;

function CreateToolhelp32Snapshot(Flags, ProcessId: Cardinal): Cardinal;
  external 'CreateToolhelp32Snapshot@kernel32.dll stdcall';
function Process32First(Snapshot: Cardinal; var Entry: TProcessEntry32): Boolean;
  external 'Process32FirstW@kernel32.dll stdcall';
function Process32Next(Snapshot: Cardinal; var Entry: TProcessEntry32): Boolean;
  external 'Process32NextW@kernel32.dll stdcall';
function CloseHandle(Handle: Cardinal): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function OpenExistingFile(Name: String; Access, Share, Security, Disposition, Flags, Template: Cardinal): Cardinal;
  external 'CreateFileW@kernel32.dll stdcall';
function DeleteFileOnRestart(FileName: String; NewName, Flags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';
procedure NotifyShell(EventId, Flags, Item1, Item2: Cardinal);
  external 'SHChangeNotify@shell32.dll stdcall';

var
  HasExistingExeInstall: Boolean;
  LegacyExplorerMenuRestartRequired: Boolean;

function TryPackMenuVersion(Version: String; var Packed: Int64): Boolean;
var
  Parts: array[0..3] of Word;
  I, PartIndex, PartStart, Number: Integer;
begin
  Result := False;
  PartIndex := 0;
  PartStart := 1;
  Version := Version + '.';
  for I := 1 to Length(Version) do
  begin
    if Version[I] = '.' then
    begin
      if (PartIndex > 3) or (I = PartStart) then exit;
      Number := StrToIntDef(Copy(Version, PartStart, I - PartStart), -1);
      if (Number < 0) or (Number > 65535) then exit;
      Parts[PartIndex] := Number;
      PartIndex := PartIndex + 1;
      PartStart := I + 1;
    end
    else if (Version[I] < '0') or (Version[I] > '9') then
      exit;
  end;
  if PartIndex < 3 then exit;
  if PartIndex = 3 then Parts[3] := 0;
  Packed := PackVersionComponents(Parts[0], Parts[1], Parts[2], Parts[3]);
  Result := True;
end;

procedure RemoveExplorerMenuHandler(Key, MenuClsid: String);
var
  RegisteredClsid: String;
begin
  if RegQueryStringValue(HKCU, Key, '', RegisteredClsid) and (CompareText(RegisteredClsid, MenuClsid) = 0) then
    RegDeleteKeyIncludingSubkeys(HKCU, Key);
end;

procedure UnregisterExplorerMenu;
var
  Server: String;
begin
  if not RegQueryStringValue(HKCU, MenuClassKey + '\InprocServer32', '', Server) or
     (CompareText(Server, ExpandConstant('{app}\DimzipMenu-{#AppVersion}.dll')) <> 0) then exit;

  RemoveExplorerMenuHandler('Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\DIMZIP', MenuClsid);
  RemoveExplorerMenuHandler('Software\Classes\Directory\Background\shellex\ContextMenuHandlers\DIMZIP', MenuClsid);
  RegDeleteKeyIncludingSubkeys(HKCU, MenuClassKey);
  { Notify asynchronously. Explorer can still retain a previously loaded module. }
  NotifyShell(SHCNE_ASSOCCHANGED, 0, 0, 0);
end;

procedure RemoveArchiveFallback(FormatName: String);
var
  Key, ProgId, Existing, Previous: String;
begin
  Key := 'Software\Classes\.' + FormatName;
  ProgId := 'DIMZIP.Archive.' + FormatName;
  if RegQueryStringValue(HKCU, Key, 'DIMZIP.FallbackProgId', Existing) and (CompareText(Existing, ProgId) = 0) then
  begin
    if RegQueryStringValue(HKCU, Key, '', Existing) and (CompareText(Existing, ProgId) = 0) then
    begin
      if RegQueryStringValue(HKCU, Key, 'DIMZIP.PreviousProgId', Previous) and (CompareText(Previous, 'ArchiveFolder') = 0) then
        RegWriteStringValue(HKCU, Key, '', 'ArchiveFolder')
      else
        RegDeleteValue(HKCU, Key, '');
    end;
    RegDeleteValue(HKCU, Key, 'DIMZIP.PreviousProgId');
    RegDeleteValue(HKCU, Key, 'DIMZIP.FallbackProgId');
  end;
  RegDeleteValue(HKCU, Key + '\OpenWithProgids', ProgId);
  { Safety net when the application could not run: never leave a choice for a removed app. }
  Key := 'Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.' + FormatName + '\UserChoice';
  if RegQueryStringValue(HKCU, Key, 'ProgId', Existing) and (CompareText(Existing, ProgId) = 0) then
    RegDeleteKeyIncludingSubkeys(HKCU, Key);
end;

{ Windows keeps a loaded DLL from being deleted but lets it be moved on the same drive.
  Moving it out lets the application folder disappear right away, without a restart. }
function MoveLoadedMenuAside(FileName: String): Boolean;
var
  Target: String;
begin
  Target := GenerateUniqueName(ExpandConstant('{win}\Temp'), '.tmp');
  Result := RenameFile(FileName, Target);
  if not Result then
  begin
    Log('Could not move the loaded DIMZIP Explorer menu DLL: ' + IntToStr(DLLGetLastError));
    exit;
  end;
  Log('Moved the loaded DIMZIP Explorer menu DLL to ' + Target);
  if not DeleteFileOnRestart(Target, 0, MOVEFILE_DELAY_UNTIL_REBOOT) then
    Log('Could not queue removal of the moved DLL: ' + IntToStr(DLLGetLastError));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Folder, FileName, NameVersion: String;
  Entry: TFindRec;
  CurrentVersion, LegacyVersion: Int64;
  ResultCode: Integer;
begin
  if CurUninstallStep <> usUninstall then exit;
  UnregisterExplorerMenu;
  { Gives formats back to the app that opened them before DIMZIP. Must run before the files are removed. }
  if not Exec(ExpandConstant('{app}\Dimzip.exe'), '--release-defaults', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Log('Could not release default apps: ' + SysErrorMessage(ResultCode));
#sub ClearArchiveFallback
  RemoveArchiveFallback('{#Ext}');
#endsub
#for {Index = 0; Index < DimOf(Formats); Index++} Ext = Formats[Index], ClearArchiveFallback
  if not TryPackMenuVersion('{#AppVersion}', CurrentVersion) then exit;

  { Covers this version and any previous one that was still loaded during an upgrade. }
  Folder := AddBackslash(ExpandConstant('{app}'));
  if not FindFirst(Folder + MenuFilePrefix + '*' + MenuFileSuffix, Entry) then exit;
  try
    repeat
      if ((Entry.Attributes and (FILE_ATTRIBUTE_DIRECTORY or FILE_REPARSE_POINT_ATTRIBUTE)) = 0) and
         (CompareText(Copy(Entry.Name, 1, Length(MenuFilePrefix)), MenuFilePrefix) = 0) and
         (CompareText(ExtractFileExt(Entry.Name), MenuFileSuffix) = 0) then
      begin
        NameVersion := Copy(Entry.Name, Length(MenuFilePrefix) + 1,
          Length(Entry.Name) - Length(MenuFilePrefix) - Length(MenuFileSuffix));
        if TryPackMenuVersion(NameVersion, LegacyVersion) and
           (ComparePackedVersion(LegacyVersion, CurrentVersion) <= 0) then
        begin
          FileName := Folder + Entry.Name;
          if not DeleteFile(FileName) and FileExists(FileName) and not MoveLoadedMenuAside(FileName) then
          begin
            if DeleteFileOnRestart(FileName, 0, MOVEFILE_DELAY_UNTIL_REBOOT) then
            begin
              LegacyExplorerMenuRestartRequired := True;
              Log('Queued removal of DIMZIP Explorer menu DLL: ' + FileName);
            end
            else
              Log('Could not queue removal of DIMZIP Explorer menu DLL: ' + IntToStr(DLLGetLastError));
          end;
        end;
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function UninstallNeedRestart: Boolean;
begin
  Result := LegacyExplorerMenuRestartRequired;
end;

function CanReplaceExplorerMenu: Boolean;
var
  FileName: String;
  Handle: Cardinal;
begin
  { Only the incoming version's DLL is replaced. Previous versions can remain loaded. }
  FileName := ExpandConstant('{app}') + '\DimzipMenu-{#AppVersion}.dll';
  Result := True;
  if not FileExists(FileName) then exit;

  { Probe access to the existing file, then close the handle without changing it. }
  Handle := OpenExistingFile(FileName, GENERIC_WRITE or DELETE_ACCESS, SHARE_ALL, 0,
    OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, 0);
  Result := Handle <> INVALID_HANDLE_VALUE;
  if Result then
    CloseHandle(Handle)
  else
    Log('Cannot replace the DIMZIP Explorer menu DLL: ' + IntToStr(DLLGetLastError));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Snapshot: Cardinal;
  Entry: TProcessEntry32;
  Found: Boolean;
  ExeName: String;
  I, ErrorCode: Integer;
begin
  Result := '';
  Snapshot := CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
  if Snapshot = INVALID_HANDLE_VALUE then
  begin
    ErrorCode := DLLGetLastError;
    Log('Could not inspect running processes: ' + IntToStr(ErrorCode));
    Result := CustomMessage('CheckDimzipFailed');
    exit;
  end;

  try
    Entry.Size := SizeOf(Entry);
    Found := Process32First(Snapshot, Entry);
    while Found do
    begin
      ExeName := '';
      for I := 0 to 259 do
      begin
        if Entry.ExeFile[I] = #0 then break;
        ExeName := ExeName + Entry.ExeFile[I];
      end;
      if CompareText(ExeName, 'Dimzip.exe') = 0 then
      begin
        Log('Setup stopped before installation because DIMZIP is running.');
        Result := CustomMessage('CloseDimzipBeforeInstall');
        exit;
      end;
      Found := Process32Next(Snapshot, Entry);
    end;
    ErrorCode := DLLGetLastError;
    if ErrorCode <> ERROR_NO_MORE_FILES then
    begin
      Log('Could not enumerate running processes: ' + IntToStr(ErrorCode));
      Result := CustomMessage('CheckDimzipFailed');
    end;
  finally
    CloseHandle(Snapshot);
  end;
  if (Result = '') and not CanReplaceExplorerMenu then
    Result := CustomMessage('ExplorerMenuLocked');
end;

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

procedure RemovePreviousShortcut(NewPath, OldPath, Arguments: String);
var
  Shell, Link: Variant;
  Target, Params: String;
begin
  { File names ignore case, so DIMZip and DIMZIP are one shortcut and must not be removed as the "old" one. }
  if (CompareText(NewPath, OldPath) = 0) or not (FileExists(NewPath) and FileExists(OldPath)) then exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(OldPath);
    Target := Link.TargetPath;
    Params := Link.Arguments;
    if (CompareText(Target, ExpandConstant('{app}\Dimzip.exe')) = 0) and
       (Params = Arguments) then
      if DeleteFile(OldPath) and (Arguments = '') then
        RemoveDir(ExtractFileDir(OldPath));
  except
    Log('Could not inspect previous DIMZIP shortcut: ' + OldPath);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  OldProduct, OldSendTo: String;
begin
  if (CurStep <> ssPostInstall) or not HasExistingExeInstall then exit;
  { Korean installs up to 0.1.53 used this Start menu name. The Korean and English names now differ only in case. }
  OldProduct := #46372#51665;
  if ActiveLanguage = 'english' then
    OldSendTo := 'DIMZIP으로 압축하기'
  else
    OldSendTo := 'Compress with DIMZIP';
  RemovePreviousShortcut(ExpandConstant('{group}\{cm:Product}.lnk'),
    ExpandConstant('{commonprograms}\') + OldProduct + '\' + OldProduct + '.lnk', '');
  if WizardIsTaskSelected('sendto') then
    RemovePreviousShortcut(ExpandConstant('{usersendto}\{cm:SendToShortcut}.lnk'),
      ExpandConstant('{usersendto}\') + OldSendTo + '.lnk', '--create');
end;
