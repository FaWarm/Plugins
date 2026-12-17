@echo off
chcp 65001 >nul
REM 把 SolidWorks 一键导出的 DWG 中，位于图层 0 的视图投影几何线归到国标 01 粗实线层。
REM 用法：把 DWG 文件拖放到本 BAT 上，或在命令行传入 DWG 路径。
REM 依赖：Python 3 + ezdxf（pip install ezdxf）+ LibreDWG 的 dwg2dxf/dxf2dwg.exe。
REM       若 LibreDWG 不在临时目录，请设置环境变量 LIBREDWG_DIR 指向其 exe 所在目录。

setlocal
set "PY=python"
set "SCRIPT=%~dp0postprocess_geometry_layers.py"

if "%~1"=="" (
    echo 用法：将导出的 DWG 文件拖放到本脚本上，或传入 DWG 路径。
    pause
    exit /b 1
)

"%PY%" "%SCRIPT%" "%~1"
if errorlevel 1 (
    echo.
    echo 后处理失败。请确认：1) Python 可用 2) 已 pip install ezdxf 3) LibreDWG 工具路径正确。
    pause
)
endlocal
