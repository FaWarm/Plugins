@echo off
setlocal EnableExtensions EnableDelayedExpansion
rem Windows 10 build. Win10's legacy conhost pops/repaints a console window for
rem every powershell.exe launched from a bat, so automatic UAC elevation flashes.
rem This variant uses fltmc (no window, no LanmanServer dependency) to detect and
rem asks for an explicit elevated run -- the approach verified to work on Win10.
set "SCRIPTDIR=%~dp0"
if not defined TEMP set "TEMP=%SCRIPTDIR%"
set "LOG=%TEMP%\SwDrawingToolsAddin-install.log"
set "LOCALLOG=%SCRIPTDIR%install-log.txt"
set "PSLOG=%TEMP%\SwDrawingToolsAddin-install-ps-console.log"

call :log "=== install-win10.bat %DATE% %TIME% ==="
call :log "SCRIPTDIR=%SCRIPTDIR%"
call :log "LOG=%LOG%"
call :log "LOCALLOG=%LOCALLOG%"
call :log "PSLOG=%PSLOG%"

if not exist "%SCRIPTDIR%files\install.ps1" goto :missing_ps
if not exist "%SCRIPTDIR%files\install-hklm.reg" goto :missing_reg

rem SWDT_NO_ELEVATE=1 skips the admin check for diagnostics.
if /i "%SWDT_NO_ELEVATE%"=="1" goto :begin

rem fltmc is a console builtin: no new window, no powershell process.
rem net session is only a fallback if fltmc itself is missing (rc=9009).
fltmc >nul 2>&1
set "ADMINRC=%errorlevel%"
if "%ADMINRC%"=="9009" (
  net session >nul 2>&1
  set "ADMINRC=!errorlevel!"
)
call :log "ADMIN_CHECK_RC=%ADMINRC% (fltmc/net session, win10)"
if "%ADMINRC%"=="0" goto :begin

rem Not elevated: do NOT spawn powershell for elevation on Win10 (it flashes).
call :log "Win10: not elevated; manual administrator run required."
echo.
echo ============================================================
echo  ADMINISTRATOR RIGHTS REQUIRED
echo ============================================================
echo  Windows 10: automatic elevation flashes console windows.
echo  Please close this window, then RIGHT-CLICK this file and
echo  choose "Run as administrator".
echo    %~nx0
echo.
echo  Or run from an administrator PowerShell:
echo    cd /d "%~dp0"
echo    powershell -NoProfile -ExecutionPolicy Bypass -File "files\install.ps1"
echo ============================================================
echo.
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:begin
call :log "Running elevated (or SWDT_NO_ELEVATE=1)."
echo SwDrawingToolsAddin offline installer (Win10)
echo Log: %LOCALLOG%
echo.

tasklist /FI "IMAGENAME eq SLDWORKS.exe" | find /I "SLDWORKS.exe" >nul
if %errorlevel% equ 0 (
  echo WARNING: SolidWorks is running. Close it before installing.
  echo Press any key to continue anyway, or Ctrl+C to abort.
  call :log "WARNING: SolidWorks is running."
  if /i not "%SWDT_NO_PAUSE%"=="1" pause
)

call :log "Invoking files\install.ps1 with args: %*"
powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPTDIR%files\install.ps1" %* >"%PSLOG%" 2>&1
set "PSRC=%errorlevel%"
if exist "%PSLOG%" (
  type "%PSLOG%"
  type "%PSLOG%" >>"%LOCALLOG%" 2>&1
)
call :log "POWERSHELL_EXIT=%PSRC%"
if not "%PSRC%"=="0" goto :fail

reg query "HKLM\SOFTWARE\SolidWorks\Addins\{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}" >nul 2>&1
if %errorlevel% neq 0 (
  echo Applying HKLM registry fallback...
  call :log "Applying HKLM registry fallback."
  regedit /s "%SCRIPTDIR%files\install-hklm.reg"
  call :wait_hklm
  if not "!HKLMOK!"=="1" (
    call :log "ERROR: HKLM registration failed."
    echo ERROR: HKLM registration failed. Run this bat as administrator.
    goto :fail
  )
)

echo.
echo Done. The add-in is registered for HKCU and HKLM.
echo Restart SolidWorks, then enable it via Tools ^> Add-ins (check "Drawing Tools").
echo Log: %LOCALLOG%
call :log "INSTALL_OK"
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 0

:missing_ps
call :log "ERROR: missing files\install.ps1 under %SCRIPTDIR%"
echo ERROR: files\install.ps1 is missing.
echo Extract the whole zip first; do not run this from inside the archive.
echo Log: %LOCALLOG%
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:missing_reg
call :log "ERROR: missing files\install-hklm.reg under %SCRIPTDIR%"
echo ERROR: files\install-hklm.reg is missing. Please use a complete package.
echo Log: %LOCALLOG%
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:fail
echo.
echo Installation failed. See errors above.
echo Log: %LOCALLOG%
call :log "INSTALL_FAILED"
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:wait_hklm
rem regedit /s returns before the import finishes; poll up to ~15s.
set "HKLMOK="
for /L %%i in (1,1,15) do (
  reg query "HKLM\SOFTWARE\SolidWorks\Addins\{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}" >nul 2>&1
  if !errorlevel! equ 0 (
    set "HKLMOK=1"
    goto :wait_hklm_done
  )
  ping -n 2 127.0.0.1 >nul
)
:wait_hklm_done
exit /b 0

:log
>>"%LOG%" 2>&1 echo %*
>>"%LOCALLOG%" 2>&1 echo %*
exit /b 0
