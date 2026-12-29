@echo off
setlocal
cd /d "%~dp0..\build"
if not defined VSCMD_VER call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
cl /nologo /MT /W4 base\driver\kmd\test\perf_data_test.c || exit /b 1
perf_data_test.exe || exit /b 1
cl /nologo /MT /W4 /WX /EHsc /std:c++17 ..\native\test-telemetry.cpp || exit /b 1
test-telemetry.exe || exit /b 1
cl /nologo /MT /W4 /WX /EHsc /std:c++17 ../native/test-pattern-check.cpp || exit /b 1
test-pattern-check.exe || exit /b 1
cl /nologo /MT /W4 /WX /EHsc /std:c++17 ..\native\test-dx9-pixels.cpp || exit /b 1
test-dx9-pixels.exe || exit /b 1
cl /nologo /MT /EHsc /std:c++17 base\driver\umd\app-settings\app-settings-test.cpp || exit /b 1
app-settings-test.exe || exit /b 1
