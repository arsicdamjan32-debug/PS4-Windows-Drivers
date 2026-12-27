cmake_minimum_required(VERSION 3.21)
project(Liverpool LANGUAGES CXX)
if(NOT MSVC OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "Select the x64 MSVC toolchain")
endif()
add_library(LiverpoolGpu SHARED src/Gpu.cpp src/Vulkan.cpp src/Frames.h native/ps4gpu_ioctl.h)
target_include_directories(LiverpoolGpu PRIVATE build/base/driver/kmd build/mesa-pro/mesa/include)
target_compile_features(LiverpoolGpu PRIVATE cxx_std_17)
target_compile_options(LiverpoolGpu PRIVATE /W4 /EHsc)
set_property(TARGET LiverpoolGpu PROPERTY MSVC_RUNTIME_LIBRARY MultiThreaded)
target_link_libraries(LiverpoolGpu PRIVATE dxgi user32 gdi32 pdh shlwapi d3d11 advapi32)
file(GLOB ui CONFIGURE_DEPENDS src/*.cs)
# The standalone CMake panel can run without the optional comparison kit.
set(software_catalog)
if(EXISTS "${CMAKE_CURRENT_SOURCE_DIR}/build/softgl.sha256")
    set(software_catalog /resource:build/softgl.sha256,softgl.sha256)
endif()
if(EXISTS "${CMAKE_CURRENT_SOURCE_DIR}/build/probe32.sha256")
    list(APPEND software_catalog /resource:build/probe32.sha256,probe32.sha256)
endif()
add_custom_target(Panel ALL
    COMMAND "${CMAKE_COMMAND}" -E env --unset=LIB "$ENV{SystemRoot}/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /target:winexe /platform:x64
        /resource:src/payload.sha256,payload.sha256 /resource:src/Sign.ps1,Sign.ps1 ${software_catalog} /optimize+ /codepage:65001
        "/out:$<TARGET_FILE_DIR:LiverpoolGpu>/Liverpool.exe" /reference:System.IO.Compression.dll /reference:System.Web.Extensions.dll "src\\*.cs"
    WORKING_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}"
    DEPENDS LiverpoolGpu ${ui} src/payload.sha256 src/Sign.ps1 VERBATIM)
add_executable(FrameTest EXCLUDE_FROM_ALL native/test-frames.cpp)
target_compile_features(FrameTest PRIVATE cxx_std_17)
add_executable(Compact WIN32 src/Compact.cpp)
target_compile_features(Compact PRIVATE cxx_std_17)
set_property(TARGET Compact PROPERTY MSVC_RUNTIME_LIBRARY MultiThreaded)
target_link_libraries(Compact PRIVATE gdi32 user32 comdlg32)
add_dependencies(Panel Compact)
# Private runtimes remain optional for a standalone panel build.
foreach(folder IN ITEMS Win32 Vulkan)
    if(IS_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/Panel/${folder}")
        add_custom_command(TARGET Panel POST_BUILD COMMAND "${CMAKE_COMMAND}" -E copy_directory
            "${CMAKE_CURRENT_SOURCE_DIR}/Panel/${folder}" "$<TARGET_FILE_DIR:LiverpoolGpu>/${folder}" VERBATIM)
    endif()
endforeach()
target_link_libraries(FrameTest PRIVATE d3d11 user32)
