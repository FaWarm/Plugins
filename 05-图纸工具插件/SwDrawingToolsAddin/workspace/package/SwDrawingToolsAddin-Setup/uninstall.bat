@echo off
setlocal EnableExtensions EnableDelayedExpansion
rem Smart entry: pick the OS-specific script, then dispatch.
rem Prefer ProductName (what the user sees) over CurrentBuild: some machines
rem report "Windows 10" in ProductName while carrying a Win11 kernel build,
rem and those machines exhibit the Win10 console-flash behaviour.
rem Users can always call uninstall-win10.bat / uninstall-win11.bat directly.
set "PRODUCT="
for /f "tokens=2*" %%A in ('reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion" /v ProductName 2^>nul ^| find /I "ProductName"') do set "PRODUCT=%%B"
set "FLAVOR="
if defined PRODUCT (
  echo %PRODUCT% | find /I "Windows 11" >nul
  if !errorlevel! equ 0 set "FLAVOR=win11"
  echo %PRODUCT% | find /I "Windows 10" >nul
  if !errorlevel! equ 0 set "FLAVOR=win10"
)
if not defined FLAVOR (
  rem Fallback: Win11 is build 22000+ (both kernels report 10.0.x).
  set "BUILD="
  for /f "tokens=2*" %%A in ('reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion" /v CurrentBuild 2^>nul ^| find /I "CurrentBuild"') do set "BUILD=%%B"
  set "BUILDNUM="
  if defined BUILD for /f "tokens=1 delims=. " %%a in ("!BUILD!") do set "BUILDNUM=%%a"
  if defined BUILDNUM if !BUILDNUM! GEQ 22000 (set "FLAVOR=win11") else (set "FLAVOR=win10")
)
set "TARGET=%~dp0uninstall-%FLAVOR%.bat"
if not exist "%TARGET%" (
  echo ERROR: missing %TARGET%
  echo Extract the whole zip first; do not run this from inside the archive.
  pause
  exit /b 1
)
call "%TARGET%" %*
set "RC=%errorlevel%"
exit /b %RC%
