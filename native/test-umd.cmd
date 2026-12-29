@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
if /i "%~1"=="32" (
   set "ENV=vcvarsamd64_x86.bat"
   set "ARCH=i686"
   set "SUFFIX=32"
) else if /i "%~1"=="64" (
   set "ENV=vcvars64.bat"
   set "ARCH=x86_64"
   set "SUFFIX="
) else exit /b 2
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\%ENV%" || exit /b 1
set "TEST=build\test-umd%~1"
set "PRESENT=build\test-present%~1"
set "BASE=..\PS4-Windows-Drivers\ps4gpu"
set "PATH=%CD%\build\llvm-mingw-20261215-ucrt-x86_64\bin;%PATH%"
set "CLANG=%CD%\build\llvm-mingw-20261215-ucrt-x86_64\bin\clang-23.exe"
if not exist "%CLANG%" exit /b 1
"%CLANG%" --driver-mode=cl --target=%ARCH%-pc-windows-msvc /std:c++17 /W4 /WX /MT /O2 /EHsc /Fo%PRESENT%.obj /Fe%PRESENT%.exe native\test-present.cpp || exit /b 1
%PRESENT%.exe || exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /platform:x64 /out:%PRESENT%-consumer.exe src\PresentChannel.cs native\test-present.cs || exit /b 1
%PRESENT%-consumer.exe %PRESENT%.exe || exit /b 1
"%CLANG%" --driver-mode=cl --target=%ARCH%-pc-windows-msvc /std:c++17 /W4 /WX /MT /O2 /EHsc /Ibuild\mesa-pro\mesa\include /Fo%TEST%.obj /Fe%TEST%.exe native\test-wow.cpp /link user32.lib gdi32.lib || exit /b 1
%TEST%.exe vulkan %BASE%\amdgpu_wddm_radv_d3d11%SUFFIX%.dll || exit /b 1
%TEST%.exe dxvk %BASE%\amdgpu_wddm_dxvk%SUFFIX%.dll || exit /b 1
if "%~1"=="64" %TEST%.exe vkd3d %BASE%\amdgpu_wddm_vkd3d.dll %BASE%\amdgpu_wddm_d3d12.dll || exit /b 1
exit /b 0
