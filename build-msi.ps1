[CmdletBinding()]
param(
    [string]$AppDirectory,
    [string]$Wix
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Add-WixElement($Parent, [string]$Name, [hashtable]$Attributes) {
    $element = $Parent.OwnerDocument.CreateElement($Name, $Parent.NamespaceURI)
    foreach ($attribute in $Attributes.GetEnumerator()) {
        $element.SetAttribute($attribute.Key, $attribute.Value)
    }
    [void]$Parent.AppendChild($element)
    return $element
}

function Get-ComponentGuid([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes("DIMZIP MSI per-machine component/$($Path.ToLowerInvariant())"))
        return [Guid]::new([byte[]]$digest[0..15]).ToString('D')
    } finally { $sha.Dispose() }
}

function Test-PlainOutputPath([string]$Path) {
    for ($current = [IO.Path]::GetFullPath($Path); $current; $current = [IO.Path]::GetDirectoryName($current)) {
        if ((Test-Path -LiteralPath $current) -and
            ((Get-Item -LiteralPath $current -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            return $false
        }
    }
    return $true
}

if (-not $AppDirectory) { $AppDirectory = Join-Path $PSScriptRoot 'release\app-candidate' }
if (-not $Wix) { $Wix = Join-Path $PSScriptRoot 'tools\vendor\wix\wix.exe' }
$Wix = (Resolve-Path -LiteralPath $Wix).Path
$AppDirectory = (Resolve-Path -LiteralPath $AppDirectory).Path
$buildLock = & (Join-Path $PSScriptRoot 'scripts\lock-build.ps1')
$stage = $null
$oldRollForward = $env:DOTNET_ROLL_FORWARD
try {
    & (Join-Path $PSScriptRoot 'tools\Test-Package.ps1') -AppDirectory $AppDirectory -RequireDistribution
    $manifestFile = Join-Path $AppDirectory 'build-manifest.json'
    $manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
    [xml]$project = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\Dimzip.Desktop\Dimzip.Desktop.csproj') -Raw
    $version = [string]$project.Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$' -or $manifest.version -ne $version) {
        throw 'The MSI requires a verified net481 package matching the three-part application version.'
    }

    [xml]$source = @"
<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
  <Package Name="딤집 v$version" Manufacturer="AAStudio.kr" Version="$version" Scope="perMachine" Codepage="949" Language="1042"
           UpgradeCode="D6AA84A9-B88B-4E7D-A2D5-EEB4C4D697F3">
    <MajorUpgrade Schedule="afterInstallInitialize" DowngradeErrorMessage="더 최신 버전의 딤집이 이미 설치되어 있습니다." />
    <MediaTemplate EmbedCab="yes" CompressionLevel="high" />
    <StandardDirectory Id="ProgramFiles64Folder">
      <Directory Id="INSTALLFOLDER" Name="DIMZip" />
    </StandardDirectory>
    <StandardDirectory Id="ProgramMenuFolder">
      <Directory Id="DimzipStartMenuFolder" Name="딤집" />
    </StandardDirectory>
    <!-- Windows Installer prefixes raw registry DWORD values with #. -->
    <Property Id="DIMZIP_NETFX_RELEASE">
      <RegistrySearch Id="FindFrameworkRelease" Root="HKLM" Key="SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" Name="Release" Type="raw" Bitness="always32" />
    </Property>
    <Launch Condition="Installed OR (DIMZIP_NETFX_RELEASE AND DIMZIP_NETFX_RELEASE &gt;= &quot;#533320&quot;)"
            Message="딤집을 실행하려면 .NET Framework 4.8.1 이상이 필요합니다." />
    <Property Id="DIMZIP_MACHINE_EXE">
      <RegistrySearch Id="FindMachineExe" Root="HKLM" Key="Software\Microsoft\Windows\CurrentVersion\Uninstall\{A34DF07D-5CD0-47A1-BF93-81670BBE7354}_is1" Name="UninstallString" Type="raw" Bitness="always64" />
    </Property>
    <Property Id="DIMZIP_USER_EXE">
      <RegistrySearch Id="FindUserExe" Root="HKCU" Key="Software\Microsoft\Windows\CurrentVersion\Uninstall\{A34DF07D-5CD0-47A1-BF93-81670BBE7354}_is1" Name="UninstallString" Type="raw" />
    </Property>
    <Property Id="DIMZIP_USER_MSI">
      <RegistrySearch Id="FindUserMsi" Root="HKCU" Key="Software\DIMZIP\MSI" Name="Folders" Type="raw" />
    </Property>
    <Launch Condition="Installed OR NOT (DIMZIP_MACHINE_EXE OR DIMZIP_USER_EXE OR DIMZIP_USER_MSI)"
            Message="Windows 설정의 설치된 앱에서 기존 딤집 설치를 제거한 후 다시 실행하세요." />
    <Property Id="DIMZIP_EXE_MENU">
      <RegistrySearch Id="FindExeMenu" Root="HKCU" Key="Software\Classes\AllFilesystemObjects\shellex\ContextMenuHandlers\DIMZIP" Type="raw" Bitness="always64" />
    </Property>
    <Property Id="DIMZIP_EXE_CASCADE">
      <RegistrySearch Id="FindExeCascade" Root="HKCU" Key="Software\Classes\*\shell\DIMZIP.Menu" Name="MUIVerb" Type="raw" />
    </Property>
    <Property Id="DIMZIP_EXE_LEGACY_MENU">
      <RegistrySearch Id="FindLegacyExeMenu" Root="HKCU" Key="Software\Classes\*\shell\DIMZIP.CompressZip" Type="raw" />
    </Property>
    <Feature Id="Dimzip" Title="딤집" Level="1" />
  </Package>
</Wix>
"@
    $package = $source.DocumentElement.Package
    $feature = $package.Feature
    [void](Add-WixElement $package 'Icon' @{
        Id = 'Dimzip.exe'; SourceFile = (Join-Path $PSScriptRoot 'src\Dimzip.Desktop\Assets\Dimzip.ico')
    })
    [void](Add-WixElement $package 'Property' @{ Id = 'ARPPRODUCTICON'; Value = 'Dimzip.exe' })
    $installFolder = $package.StandardDirectory[0].Directory
    $folders = @{ '' = $installFolder }
    $menuFileName = "DimzipMenu-$version.dll"
    if (-not (Test-Path -LiteralPath (Join-Path $AppDirectory $menuFileName) -PathType Leaf)) {
        throw 'The verified app package is missing its versioned Explorer menu DLL.'
    }
    $payload = @($manifest.files | ForEach-Object { [string]$_.path }) + 'build-manifest.json'
    foreach ($path in $payload) {
        $parts = $path.Replace('\', '/').Split('/')
        $parentPath = ''
        for ($index = 0; $index -lt $parts.Count - 1; $index++) {
            $folderName = $parts[$index]
            $folderPath = "$parentPath/$folderName"
            if (-not $folders.ContainsKey($folderPath)) {
                $folders[$folderPath] = Add-WixElement $folders[$parentPath] 'Directory' @{
                    Id = "PayloadDirectory$($folders.Count)"; Name = $folderName
                }
            }
            $parentPath = $folderPath
        }

        $guid = Get-ComponentGuid "file/$path"
        $componentId = 'File_' + $guid.Replace('-', '')
        $component = Add-WixElement $folders[$parentPath] 'Component' @{ Id = $componentId; Guid = $guid }
        $fileId = if ($path -ceq 'Dimzip.exe') { 'DimzipExe' } else { 'Payload_' + $componentId }
        $file = Add-WixElement $component 'File' @{ Id = $fileId; Source = (Join-Path $AppDirectory $path); KeyPath = 'yes' }
        if ($fileId -eq 'DimzipExe') {
            [void](Add-WixElement $file 'Shortcut' @{
                Id = 'DimzipStartMenu'; Directory = 'DimzipStartMenuFolder'; Name = '딤집'
                WorkingDirectory = 'INSTALLFOLDER'; Advertise = 'yes'; Icon = 'Dimzip.exe'; IconIndex = '0'
            })
            [void](Add-WixElement $component 'RemoveFolder' @{
                Id = 'RemoveDimzipStartMenuFolder'; Directory = 'DimzipStartMenuFolder'; On = 'uninstall'
            })
        }
        [void](Add-WixElement $feature 'ComponentRef' @{ Id = $componentId })
    }

    $cleanup = Add-WixElement $installFolder 'Component' @{ Id = 'FolderCleanup'; Guid = (Get-ComponentGuid 'folders') }
    [void](Add-WixElement $cleanup 'RegistryValue' @{
        Root = 'HKLM'; Key = 'Software\DIMZIP\MSI'; Name = 'Folders'; Type = 'integer'; Value = '1'; KeyPath = 'yes'
    })
    foreach ($folder in $folders.Values) {
        [void](Add-WixElement $cleanup 'RemoveFolder' @{ Id = "Remove$($folder.Id)"; Directory = $folder.Id; On = 'uninstall' })
    }
    [void](Add-WixElement $feature 'ComponentRef' @{ Id = 'FolderCleanup' })

    # Use the same Explorer handler registration as Inno with the MSI-owned class.
    $registry = Add-WixElement $installFolder 'Component' @{
        Id = 'ExplorerMenu'; Guid = (Get-ComponentGuid 'explorer-menu')
        Condition = 'NOT (DIMZIP_EXE_MENU OR DIMZIP_EXE_CASCADE OR DIMZIP_EXE_LEGACY_MENU)'
        Bitness = 'always64'
    }
    [void](Add-WixElement $registry 'RegistryValue' @{
        Root = 'HKCU'; Key = 'Software\DIMZIP\MSI'; Name = 'ExplorerMenu'; Type = 'integer'; Value = '1'; KeyPath = 'yes'
    })
    $menuRows = @(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'installer\DIMZIP.iss') -Encoding UTF8 |
        Where-Object { $_ -match '^Root:' -and $_ -match 'Tasks: contextmenu\s*$' })
    if ($menuRows.Count -eq 0) { throw 'No Explorer menu entries were found.' }
    foreach ($row in $menuRows) {
        if ($row -notmatch '^Root: HKCU; Subkey: "(Software\\Classes\\[^";]+)"; ValueType: string; ValueName: "([^"]*)"; ValueData: "(.*)";(?: Flags: uninsdeletekey;)? Tasks: contextmenu\s*$') {
            throw "Unsupported Explorer menu entry: $row"
        }
        $key = $Matches[1].Replace('\ContextMenuHandlers\DIMZIP', '\ContextMenuHandlers\DIMZIP.Msi').
            Replace('{{0D016753-8D22-45C4-94BA-1F239F7F47E5}', '{82EEB0EA-079E-4B08-A0DD-A0DA133AC4F2}')
        $value = $Matches[3].Replace('""', '"').Replace('{app}\', '[INSTALLFOLDER]').
            Replace('DimzipMenu-{#AppVersion}.dll', $menuFileName).
            Replace('{{0D016753-8D22-45C4-94BA-1F239F7F47E5}', '{82EEB0EA-079E-4B08-A0DD-A0DA133AC4F2}')
        $attributes = @{ Root = 'HKCU'; Key = $key; Type = 'string'; Value = $value }
        if ($Matches[2]) { $attributes.Name = $Matches[2] }
        [void](Add-WixElement $registry 'RegistryValue' $attributes)
    }
    [void](Add-WixElement $feature 'ComponentRef' @{ Id = 'ExplorerMenu' })

    $output = Join-Path $PSScriptRoot 'release\setup'
    $stage = Join-Path $output ('.msi-staging-' + [Guid]::NewGuid().ToString('N'))
    if (-not (Test-PlainOutputPath $stage)) { throw 'The MSI output path contains a reparse point.' }
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    $wxs = Join-Path $stage 'DIMZIP.wxs'
    $source.Save($wxs)
    $installerName = "dimzip_inst_x64_$version.msi"
    $stagedInstaller = Join-Path $stage $installerName
    $env:DOTNET_ROLL_FORWARD = 'Major'
    & $Wix build -arch x64 -culture ko-KR -pdbtype none -intermediatefolder $stage -out $stagedInstaller $wxs
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $stagedInstaller -PathType Leaf)) {
        throw 'MSI compilation failed.'
    }
    & $Wix msi validate -intermediatefolder $stage $stagedInstaller
    if ($LASTEXITCODE -ne 0) { throw 'MSI database validation failed.' }

    $installer = Join-Path $output $installerName
    $sha256 = (Get-FileHash -LiteralPath $stagedInstaller -Algorithm SHA256).Hash.ToLowerInvariant()
    Move-Item -LiteralPath $stagedInstaller -Destination $installer -Force
    [IO.File]::WriteAllText("$installer.sha256", "$sha256  $installerName`r`n", [Text.Encoding]::ASCII)
    Write-Host "Windows Installer package: $installer"
} finally {
    $env:DOTNET_ROLL_FORWARD = $oldRollForward
    if ($stage -and (Test-Path -LiteralPath $stage) -and (Test-PlainOutputPath $stage)) {
        $stageDirectory = Get-Item -LiteralPath $stage
        $outputDirectory = Get-Item -LiteralPath (Join-Path $PSScriptRoot 'release\setup')
        if ($stageDirectory.Parent.FullName -eq $outputDirectory.FullName -and
            $stageDirectory.Name -match '^\.msi-staging-[0-9a-f]{32}$') {
            Remove-Item -LiteralPath $stageDirectory.FullName -Recurse -Force
        }
    }
    if ($null -ne $buildLock) { $buildLock.Dispose() }
}
