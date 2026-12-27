@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
if /i not "%VSCMD_ARG_TGT_ARCH%"=="x86" call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvarsamd64_x86.bat" || exit /b 1
if /i not "%VSCMD_ARG_TGT_ARCH%"=="x86" exit /b 1
set "PATH=%CD%\build\panel-tools\cmake\data\bin;%CD%\build\mesa-pro\tools\Scripts;%PATH%"
build\python\python.exe native\loader.py --wow %* || exit /b 1
