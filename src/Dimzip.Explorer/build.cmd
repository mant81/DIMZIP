@echo off
setlocal
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "DimzipVcRoot=%%i"
if not defined DimzipVcRoot (
    echo DIMZIP Explorer requires Visual Studio C++ Build Tools with x64 tools and a Windows SDK.
    exit /b 1
)
call "%DimzipVcRoot%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
pushd "%~dp0"
rc.exe /nologo /fo "%~2\DimzipMenu.res" DimzipMenu.rc
if errorlevel 1 exit /b 1
cl.exe /nologo /LD /MT /O2 /EHsc /W4 /WX /utf-8 /std:c++17 /Fo"%~2\DimzipMenu.obj" /Fe"%~1\DimzipMenu.dll" DimzipMenu.cpp "%~2\DimzipMenu.res" /link /IMPLIB:"%~2\DimzipMenu.lib" /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE user32.lib gdi32.lib shell32.lib ole32.lib uuid.lib
exit /b %errorlevel%
