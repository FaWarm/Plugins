@echo off
setlocal EnableExtensions
title SwTplAddin 一键更新安装

echo.
echo ============================================================
echo   SwTplAddin  一键更新 / 安装
echo   编译源码 → 部署 DLL → 注册插件
echo ============================================================
echo.

set "ROOT=%~dp0"

if not exist "%ROOT%build.ps1" goto missing_build
if not exist "%ROOT%install.ps1" goto missing_install

rem ---------- 1. 等待 SolidWorks 关闭（DLL 被占用时更新不生效） ----------
:check_sw
tasklist /FI "IMAGENAME eq SLDWORKS.exe" /NH 2>nul | find /I "SLDWORKS.exe" >nul
if errorlevel 1 goto sw_closed
echo [等待] 检测到 SolidWorks 正在运行，DLL 可能被占用。
echo        请先保存工作并关闭 SolidWorks。
set "ANS="
set /p "ANS=关闭后按回车继续（输入 Q 取消）: "
if /I "%ANS%"=="Q" goto cancelled
goto check_sw
:sw_closed
echo [OK] SolidWorks 未运行。

rem ---------- 2. 备份当前已安装的主 DLL ----------
if not exist "%LOCALAPPDATA%\SwTplAddin\SwTplAddin.dll" goto no_backup
copy /Y "%LOCALAPPDATA%\SwTplAddin\SwTplAddin.dll" "%LOCALAPPDATA%\SwTplAddin\SwTplAddin.dll.bak" >nul 2>&1
echo [OK] 已备份旧 DLL 为 SwTplAddin.dll.bak
:no_backup

rem ---------- 3. 编译 ----------
echo.
echo [1/3] 编译源码 ...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%build.ps1"
if errorlevel 1 goto build_failed

rem ---------- 4. 部署并注册（HKCU） ----------
echo.
echo [2/3] 部署 DLL 并注册到当前用户 ...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%install.ps1"
if errorlevel 1 goto install_failed

rem ---------- 5. HKLM 注册检查（Tools - Add-ins 列表需要） ----------
echo.
echo [3/3] 检查 SolidWorks 插件列表注册 ...
reg query "HKLM\SOFTWARE\SolidWorks\AddIns\{7F3E2A7C-59B4-4E4B-9C1D-6C2A0B5D9E31}" >nul 2>&1
if errorlevel 1 goto need_admin
echo [OK] HKLM 注册已存在。
goto done

:need_admin
echo [提示] HKLM 注册缺失，"工具 → 插件" 列表可能看不到本插件。
set "ANS="
set /p "ANS=是否以管理员身份补注册？(Y/N，默认 Y): "
if /I "%ANS%"=="N" goto done_no_admin
powershell.exe -NoProfile -Command "Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File','%ROOT%install-admin.ps1') -Verb RunAs -Wait"
if errorlevel 1 goto admin_failed
echo [OK] 管理员注册完成。
goto done

:done_no_admin
echo [跳过] 未执行管理员注册。

:done
echo.
echo ============================================================
echo   完成！现在可以启动 SolidWorks。
echo   请到 工具 → 插件 确认 "Part Template Library" 已勾选。
echo ============================================================
echo.
pause
exit /b 0

:missing_build
echo [错误] 找不到 build.ps1: %ROOT%build.ps1
goto fail

:missing_install
echo [错误] 找不到 install.ps1: %ROOT%install.ps1
goto fail

:build_failed
echo [错误] 编译失败，请查看上方 csc 报错。
goto fail

:install_failed
echo [错误] 安装失败（DLL 可能被占用，或注册表写入被拒绝）。
goto fail

:admin_failed
echo [错误] 管理员注册失败，可手动右键 install-admin.ps1 以管理员身份运行。
goto fail

:cancelled
echo [取消] 未做任何更改。

:fail
echo.
pause
exit /b 1
