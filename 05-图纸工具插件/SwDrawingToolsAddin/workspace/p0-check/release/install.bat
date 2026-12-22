@echo off
setlocal EnableExtensions
set "SCRIPTDIR=%~dp0"

rem Self-elevate to administrator. SWDT_NO_ELEVATE=1 skips this for diagnostics.
if "%SWDT_NO_ELEVATE%"=="1" goto :begin
net session >nul 2>&1
if %errorlevel% neq 0 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b 0
)

:begin
echo SwDrawingToolsAddin one-click installer
echo.

tasklist /FI "IMAGENAME eq SLDWORKS.exe" | find /I "SLDWORKS.exe" >nul
if %errorlevel% equ 0 (
  echo WARNING: SolidWorks is running. Close it before installing.
  echo Press any key to continue anyway, or Ctrl+C to abort.
  pause
)

echo [1/3] Check prebuilt DLL...
if not exist "%SCRIPTDIR%bin\SwDrawingToolsAddin.dll" goto :fail
if %errorlevel% neq 0 goto :fail

echo [2/3] Install files and registration...
powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPTDIR%install.ps1"
if %errorlevel% neq 0 goto :fail

echo [3/3] Import HKLM registration fallback...
if exist "%SCRIPTDIR%install-hklm.reg" regedit /s "%SCRIPTDIR%install-hklm.reg"
if %errorlevel% neq 0 (
  echo WARNING: HKLM registration import failed.
)

rem Verify the HKLM Addins key so auto-load cannot silently fail.
reg query "HKLM\SOFTWARE\SolidWorks\Addins\{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}" >nul 2>&1
if %errorlevel% neq 0 (
  echo.
  echo WARNING: HKLM Addins key is MISSING - the add-in may not auto-load.
  echo Right-click install-hklm.reg and merge it as administrator, then restart SolidWorks.
) else (
  echo HKLM Addins key verified - auto-load enabled.
)

echo.
echo Done. Start SolidWorks, open a drawing, then Tools ^> Drawing Tools.
pause
exit /b 0

:fail
echo.
echo Installation failed. See errors above.
pause
exit /b 1

