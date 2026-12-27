@echo off
setlocal
cd /d "%~dp0..\build\gl7" || exit /b 1
copy /y "%~dp0ps4_frame_channel.h" "mesa\src\util\ps4_frame_channel.h" >nul || exit /b 1
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
set "LLVM=%CD%\..\llvm-mingw-20261215-ucrt-x86_64\bin"
set "WDKI=%CD%\..\microsoft.windows.wdk.x64\c\Include\10.0.26100.0"
set "PATH=%CD%\flex;%CD%\..\mesa-pro\tools;%CD%\..\mesa-pro\tools\Scripts;%LLVM%;%PATH%"
set "INCLUDE=%INCLUDE%;%WDKI%\um;%WDKI%\shared"
set "CC=clang-cl --target=x86_64-pc-windows-msvc"
set "CXX=clang-cl --target=x86_64-pc-windows-msvc"
set "CFLAGS=-fms-compatibility-version=19.44 /FI%CD%\clangcl-msvc-intrin.h"
set "CXXFLAGS=%CFLAGS%"
if exist out64\build.ninja (
    findstr /i /c:"gallium-drivers = radeonsi,softpipe" out64\meson-private\cmd_line.txt >nul || meson configure out64 -Dgallium-drivers=radeonsi,softpipe || exit /b 1
) else meson setup out64 mesa --wrap-mode=nodownload -Dbuildtype=release -Db_ndebug=true -Dforce_fallback_for=zlib -Dllvm=disabled -Damd-use-llvm=false -Dvulkan-drivers= -Dgallium-drivers=radeonsi,softpipe -Dgallium-radeonsi-wddm=true -Dgallium-va=disabled -Dgallium-mediafoundation=disabled -Dgallium-d3d10umd=true -Dgallium-d3d10-dll-name=bc250d3d_radeonsi -Dgallium-wgl-dll-name=ps4gpu_gl -Db_vscrt=mt -Ddefault_library=static -Dplatforms=windows -Dvideo-codecs= -Degl=disabled -Dglx=disabled -Dzstd=disabled -Dopengl=true -Dgles1=disabled -Dgles2=disabled -Dbuild-tests=false || exit /b 1
ninja -C out64 -j 4 src/gallium/targets/wgl/ps4gpu_gl.dll src/gallium/targets/libgl-gdi/opengl32.dll src/gallium/targets/d3d10umd/bc250d3d_radeonsi.dll || exit /b 1
cd out64 || exit /b 1
python.exe ../../../native/test-radv.py || exit /b 1
python.exe ../../../native/test-gl.py || exit /b 1
