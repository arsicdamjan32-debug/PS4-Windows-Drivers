@echo off
setlocal
cd /d "%~dp0"
if not exist build mkdir build
if not exist Panel mkdir Panel
call native\probe32.cmd || exit /b 1
if not defined VSCMD_VER call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
cl /nologo /O2 /W4 /MT /EHsc /std:c++17 /Ibuild\base\driver\kmd /Ibuild\mesa-pro\mesa\include /LD /Fo:build\ src\Gpu.cpp src\Vulkan.cpp /link /OUT:Panel\LiverpoolGpu.dll /IMPLIB:build\LiverpoolGpu.lib dxgi.lib user32.lib gdi32.lib pdh.lib shlwapi.lib d3d11.lib advapi32.lib || exit /b 1
cl /nologo /O2 /W4 /MT /EHsc /std:c++17 /Fo:build\Compact.obj src\Compact.cpp /link /SUBSYSTEM:WINDOWS /OUT:Panel\Compact.exe gdi32.lib user32.lib comdlg32.lib || exit /b 1
cl /nologo /O2 /W4 /MT /EHsc /std:c++17 /DPRO_ONLY /Fo:build\CompactPro.obj src\Compact.cpp /link /SUBSYSTEM:WINDOWS /OUT:build\CompactPro.exe gdi32.lib user32.lib comdlg32.lib || exit /b 1
cl /nologo /O2 /W4 /MT /EHsc /std:c++17 /Fo:build\SoftGL.obj native\test-gl.cpp /link /OUT:build\SoftGL.exe opengl32.lib gdi32.lib user32.lib || exit /b 1
if not exist src\Panel.cs exit /b 0
build\python\python.exe native\panel-assets.py || exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /resource:src\payload.sha256,payload.sha256 /resource:src\Sign.ps1,Sign.ps1 /resource:build\softgl.sha256,softgl.sha256 /resource:build\probe32.sha256,probe32.sha256 /optimize+ /codepage:65001 /out:Panel\Liverpool.exe /reference:System.IO.Compression.dll /reference:System.Web.Extensions.dll src\*.cs || exit /b 1
