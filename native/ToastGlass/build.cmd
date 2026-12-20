@echo off
setlocal EnableExtensions DisableDelayedExpansion
if "%~1"=="" (
  echo Usage: build.cmd output-directory ^| --check-toolchain 1>&2
  exit /b 2
)
set "OUT=%~f1"

rem Developer PowerShell can leave VSCMD_VER set while NativeAOT replaces
rem INCLUDE and LIB. Rebuild a bounded x64 environment for this call only.
set "VSCMD_VER="
set "PATH=%SystemRoot%\System32;%SystemRoot%;%SystemRoot%\System32\Wbem;%SystemRoot%\System32\WindowsPowerShell\v1.0"
for %%V in (INCLUDE EXTERNAL_INCLUDE LIB LIBPATH PATH) do set "__VSCMD_PREINIT_%%V="
for %%V in (INCLUDE EXTERNAL_INCLUDE LIB LIBPATH VSINSTALLDIR VCINSTALLDIR VCToolsInstallDir VCToolsVersion WindowsSdkDir WindowsSDKVersion WindowsSDKLibVersion UniversalCRTSdkDir UCRTVersion) do set "%%V="
set "VSROOT="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" (
  echo ToastGlass: vswhere.exe is missing. Install Visual Studio C++ Build Tools. 1>&2
  exit /b 1
)
for /f "usebackq tokens=*" %%I in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%I"
if not defined VSROOT (
  echo ToastGlass: could not find the MSVC x64 build tools. 1>&2
  exit /b 1
)
set "VSCMD_START_DIR=%CD%"
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 (
  echo ToastGlass: vcvars64.bat failed to initialize x64. 1>&2
  exit /b 1
)
set "CXX=%VCToolsInstallDir%bin\Hostx64\x64\cl.exe"
if not exist "%CXX%" (
  echo ToastGlass: x64 cl.exe missing at "%CXX%". 1>&2
  exit /b 1
)
rem Check the actual include and link search paths used by cl.exe.
for %%H in (windows.h d3d11.h d2d1_1.h dwrite_3.h windows.ui.composition.interop.h winrt\Windows.UI.Composition.h) do if "%%~$INCLUDE:H"=="" (
  echo ToastGlass: missing Windows SDK header %%H in INCLUDE. 1>&2
  exit /b 1
)
set "SDK_LIBS=ucrt.lib User32.lib Dwmapi.lib D3D11.lib D2D1.lib Dwrite.lib windowscodecs.lib Ole32.lib CoreMessaging.lib windowsapp.lib"
for %%L in (%SDK_LIBS%) do if "%%~$LIB:L"=="" (
  echo ToastGlass: missing Windows SDK x64 library %%L in LIB. 1>&2
  exit /b 1
)
if /i "%~1"=="--check-toolchain" (
  "%CXX%" /? >nul || exit /b 1
  echo ToastGlass: x64 MSVC %VCToolsVersion%, Windows SDK %WindowsSDKVersion%
  exit /b 0
)

if not exist "%OUT%" mkdir "%OUT%" || exit /b 1
pushd "%OUT%" || exit /b 1
"%CXX%" /nologo /std:c++20 /utf-8 /permissive- /O1 /Gy /Gw /EHsc /MT /DUNICODE /D_UNICODE /LD "%~dp0ToastGlass.cpp" "%~dp0Blur.cpp" /link /OUT:ToastGlass.dll /OPT:REF,ICF /NODEFAULTLIB:libucrt.lib %SDK_LIBS% /DYNAMICBASE /NXCOMPAT /Brepro
set "rc=%ERRORLEVEL%"
popd
exit /b %rc%
