@echo off
setlocal
cd /d "%~dp0..\build\mesa-pro" || exit /b 1
copy /y "%~dp0ps4_frame_channel.h" "mesa\src\util\ps4_frame_channel.h" >nul || exit /b 1
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
set "LLVM=%CD%\..\llvm-mingw-20261215-ucrt-x86_64\bin"
set "WDKI=%CD%\..\microsoft.windows.wdk.x64\c\Include\10.0.26100.0"
set "PATH=%CD%\tools;%CD%\tools\Scripts;%LLVM%;%PATH%"
set "INCLUDE=%INCLUDE%;%WDKI%\um;%WDKI%\shared"
set "CC=clang-cl --target=x86_64-pc-windows-msvc"
set "CXX=clang-cl --target=x86_64-pc-windows-msvc"
set "CFLAGS=-fms-compatibility-version=19.44"
set "CXXFLAGS=%CFLAGS%"
if not exist bin64\build.ninja meson setup bin64 mesa --wrap-mode=nodownload -Dbuildtype=release -Db_ndebug=true -Dforce_fallback_for=zlib -Dllvm=disabled -Damd-use-llvm=false -Dvulkan-drivers=amd -Dgallium-drivers= -Db_vscrt=mt -Ddefault_library=static -Dplatforms=windows -Dvideo-codecs= -Degl=disabled -Dglx=disabled -Dzstd=disabled -Dshared-glapi=disabled -Dopengl=false -Dgles1=disabled -Dgles2=disabled -Dbuild-tests=false || exit /b 1
ninja -C bin64 -j 4 src/amd/vulkan/vulkan_radeon.dll src/amd/vulkan/radeon_icd.x86_64.json || exit /b 1
cd bin64 || exit /b 1
python.exe ../../../native/test-radv.py --wsi
