@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
if /i not "%VSCMD_ARG_TGT_ARCH%"=="x86" call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvarsamd64_x86.bat" || exit /b 1
if /i not "%VSCMD_ARG_TGT_ARCH%"=="x86" exit /b 1
if not exist build\probe32 mkdir build\probe32
if not exist Panel\Win32 mkdir Panel\Win32
cl /nologo /O2 /W4 /WX /MT /EHsc /std:c++17 /Ibuild\base\driver\kmd /Ibuild\mesa-pro\mesa\include /LD /Fo:build\probe32\ src\Gpu.cpp src\Vulkan.cpp /link /OUT:Panel\Win32\LiverpoolGpu.dll /IMPLIB:build\probe32\LiverpoolGpu.lib dxgi.lib user32.lib gdi32.lib pdh.lib shlwapi.lib d3d11.lib advapi32.lib || exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x86 /define:WOW_PROBE /optimize+ /codepage:65001 /out:Panel\Win32\Probe.exe src\ProbeNative.cs src\OpenGL.cs || exit /b 1
