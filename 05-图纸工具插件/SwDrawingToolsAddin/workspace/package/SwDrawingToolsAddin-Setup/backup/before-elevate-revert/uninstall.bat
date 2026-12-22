@echo off
setlocal EnableExtensions EnableDelayedExpansion
set "SCRIPTDIR=%~dp0"
if not defined TEMP set "TEMP=%SCRIPTDIR%"
set "LOG=%TEMP%\SwDrawingToolsAddin-uninstall.log"
set "LOCALLOG=%SCRIPTDIR%uninstall-log.txt"
set "PSLOG=%TEMP%\SwDrawingToolsAddin-uninstall-ps-console.log"

call :log "=== uninstall.bat %DATE% %TIME% ==="
call :log "SCRIPTDIR=%SCRIPTDIR%"
call :log "LOG=%LOG%"
call :log "LOCALLOG=%LOCALLOG%"
call :log "PSLOG=%PSLOG%"

if not exist "%SCRIPTDIR%files\uninstall.ps1" goto :missing_ps
if not exist "%SCRIPTDIR%files\uninstall-hklm.reg" goto :missing_reg

rem Self-elevate to administrator (HKLM cleanup needs it). SWDT_NO_ELEVATE=1 skips this for diagnostics.
if /i "%SWDT_NO_ELEVATE%"=="1" goto :begin

rem Admin check via fltmc: no new console window, no LanmanServer dependency,
rem and no powershell.exe -- the latter is what made the window flash on Win10.
rem net session is only a fallback if fltmc itself is missing (rc=9009).
fltmc >nul 2>&1
set "ADMINRC=%errorlevel%"
if "%ADMINRC%"=="9009" (
  net session >nul 2>&1
  set "ADMINRC=!errorlevel!"
)
call :log "ADMIN_CHECK_RC=%ADMINRC% (fltmc/net session)"
if "%ADMINRC%"=="0" goto :begin

call :log "Not elevated; requesting UAC elevation via wscript."
echo Requesting administrator privileges. Approve the UAC prompt...
if not exist "%SCRIPTDIR%files\elevate.vbs" goto :elevate_fail
set "SWDT_BAT=%~f0"
wscript.exe //nologo "%SCRIPTDIR%files\elevate.vbs" "%SWDT_BAT%" %*
set "ELEVRC=%errorlevel%"
call :log "ELEVATION_RC=%ELEVRC%"
if not "%ELEVRC%"=="0" goto :elevate_fail
rem The elevated copy runs in its own window; this unelevated one exits quietly.
exit /b 0

:begin
call :log "Running elevated (or SWDT_NO_ELEVATE=1)."
echo SwDrawingToolsAddin offline uninstaller
echo Log: %LOCALLOG%
echo.

tasklist /FI "IMAGENAME eq SLDWORKS.exe" | find /I "SLDWORKS.exe" >nul
if %errorlevel% equ 0 (
  echo WARNING: SolidWorks is running. Close it before uninstalling.
  echo Press any key to continue anyway, or Ctrl+C to abort.
  call :log "WARNING: SolidWorks is running."
  if /i not "%SWDT_NO_PAUSE%"=="1" pause
)

call :log "Invoking files\uninstall.ps1 with args: %*"
powershell -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "%SCRIPTDIR%files\uninstall.ps1" %* >"%PSLOG%" 2>&1
set "PSRC=%errorlevel%"
if exist "%PSLOG%" (
  type "%PSLOG%"
  type "%PSLOG%" >>"%LOCALLOG%" 2>&1
)
call :log "POWERSHELL_EXIT=%PSRC%"
if not "%PSRC%"=="0" goto :fail

rem DryRun must never touch the registry, so skip the HKLM regedit fallback.
set "DRYRUN="
echo %* | find /I "-DryRun" >nul
if %errorlevel% equ 0 set "DRYRUN=1"
if defined DRYRUN (
  call :log "DryRun: HKLM registry fallback skipped."
  goto :done
)

rem HKLM cleanup may need elevation; this bat is already elevated, so merge the
rem generated reg silently if any key survived the PowerShell pass.
reg query "HKLM\SOFTWARE\SolidWorks\Addins\{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}" >nul 2>&1
if %errorlevel% equ 0 (
  echo Applying HKLM registry removal fallback...
  call :log "Applying HKLM registry removal fallback."
  regedit /s "%SCRIPTDIR%files\uninstall-hklm.reg"
  call :wait_hklm_gone
  if not "!HKLMGONE!"=="1" (
    call :log "ERROR: HKLM cleanup failed."
    echo ERROR: HKLM cleanup failed. Run this bat as administrator.
    goto :fail
  )
)

:done
echo.
if defined DRYRUN (
  echo DryRun complete. No changes were made.
  call :log "UNINSTALL_DRYRUN_OK"
) else (
  echo Done. The add-in is unregistered from HKCU and HKLM.
  echo User styles, mappings and logs are kept by default.
  echo To remove them too, run: uninstall.bat -RemoveFiles -RemoveFonts -RestoreFontMap
  call :log "UNINSTALL_OK"
)
echo Log: %LOCALLOG%
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 0

:missing_ps
call :log "ERROR: missing files\uninstall.ps1 under %SCRIPTDIR%"
echo ERROR: files\uninstall.ps1 is missing.
echo Extract the whole zip first; do not run uninstall.bat from inside the archive.
echo Log: %LOCALLOG%
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:missing_reg
call :log "ERROR: missing files\uninstall-hklm.reg under %SCRIPTDIR%"
echo ERROR: files\uninstall-hklm.reg is missing. Please use a complete package.
echo Log: %LOCALLOG%
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:elevate_fail
call :log "ERROR: elevation failed or cancelled."
echo ERROR: elevation failed or was cancelled.
echo If UAC was declined or auto-elevation is blocked on this machine,
echo run the uninstaller from an administrator PowerShell instead:
echo   cd /d "%~dp0"
echo   powershell -NoProfile -ExecutionPolicy Bypass -File "files\uninstall.ps1"
echo Log: %LOCALLOG%
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:fail
echo.
echo Uninstall failed. See errors above.
echo If HKLM keys remain, run this bat as administrator.
echo Log: %LOCALLOG%
call :log "UNINSTALL_FAILED"
if /i not "%SWDT_NO_PAUSE%"=="1" pause
exit /b 1

:wait_hklm_gone
rem regedit /s returns before the import finishes; poll up to ~15s.
set "HKLMGONE="
for /L %%i in (1,1,15) do (
  reg query "HKLM\SOFTWARE\SolidWorks\Addins\{8B42E6D1-7C53-4A90-9E1F-2D6C4A8B0F37}" >nul 2>&1
  if !errorlevel! neq 0 (
    set "HKLMGONE=1"
    goto :wait_hklm_gone_done
  )
  ping -n 2 127.0.0.1 >nul
)
:wait_hklm_gone_done
exit /b 0

:log
>>"%LOG%" 2>&1 echo %*
>>"%LOCALLOG%" 2>&1 echo %*
exit /b 0
