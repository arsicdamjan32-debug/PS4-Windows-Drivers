# Local Windows build inputs

For the **0.9.4 Windows installer**, use the [setup build and tests](../setup/README.md). Rebuild the three kernel targets and regenerate the manifest first. Fat and Slim use ps4gpu 1.0.15.0, Pro display-only uses ps4dod 1.0.0.13, and Pro WDDM uses ps4gpu 1.1.0.10. Setup runs Build.cmd to rebuild the current managed panel, x64 and x86 native panel DLLs and x86 probe. It reuses the verified 0.9.0 Mesa, DXVK, vkd3d-proton and private runtime inputs. Old native panel helpers cannot satisfy the current export and probe checks. The steps below describe the native dependencies and portable kits. Keep the official input ZIP in a separate directory when rebuilding those kits.

## Optional PS4 Pro developer archive v0.9.4-pro.1

Build the multi-model kit first. To create the optional separate PS4 Pro ZIP with the same drivers, run build/python/python.exe native/pro-kit.py. It validates the local installation manifest and panel components and builds the Pro-only panel using .NET Framework 4.8. Extract the result and run native/test-stage-plan.ps1 -ProKit with the extracted folder path for simulated checks.

## Multi-model inputs

Clone this repository into a directory named Liverpool. Place the extracted standard PS4-Windows-Drivers folder from [42EDK II v1.0.4](https://github.com/NarYuki/PS4-EDK2/releases/tag/v1.0.4) next to Liverpool. Use the Test Mode distribution. Verify that the sibling directory contains ps4gpu/ps4gpu.inf and THIRD-PARTY.md. The scripts expect that directory structure.

Create a build directory under Liverpool. These are the external inputs and SHA-256 digests used for the published test kit.

| Cached input | Source | SHA-256 |
|---|---|---|
| base.tar.gz | https://codeload.github.com/D-Ogi/amdgpu-wddm/tar.gz/d58af2be9cc84e4f09ebdc28d1f7a3573ba4ae9e | 30D879DD877373A379256027DF3819A452A3F788B5F76281F4A9979C829D7315 |
| upstream.sh | https://raw.githubusercontent.com/NarYuki/PS4-EDK2/v1.0.4/windows/ps4gpu/build.sh | E3BE893FAE19117C135B2E62E334319D52E95A3E1C797D9B70658FD2FF9B3BC2 |
| crt.c | same tag and directory | AA5129E0C6A1D78B4B482379313609052AEFD68AE73755A891A702C5CBDF3BF8 |
| prefix.h | same tag and directory | 4A803C0167FBDABDF0F989B6F94873434350A27095894C1532D9DF965265CABC |
| checkpe.py | same tag and directory | 60E6387AF112283479E928E7CE255FA759EAE0DF392B7FAD34BFD4402C402AE1 |
| microsoft.windows.wdk.x64.zip | Microsoft.Windows.WDK.x64 10.0.26100.6584 from NuGet | C393D03DFB640B5C92F546B32F6770EF68CD3AAF691956E7D66D8E2C28A1B55E |
| microsoft.windows.sdk.cpp.zip | Microsoft.Windows.SDK.CPP 10.0.26100.9457 from NuGet | 1C8B332ABBA402808880DDBA4D70E663F834DED44CF4771A2C191E9485E7CDCD |
| llvm.zip | mstorsjo/llvm-mingw release 20261215, llvm-mingw-20261215-ucrt-x86_64.zip | 3A8A99A53BA23F48E8F9C41214E3170A97AEB1B0B7D9DD2EB4E2C514669A2797 |
| git.zip | git-for-windows/git v2.56.1.windows.2, MinGit-2.56.1.2-64-bit.zip | E9A9CAD9BE796C049D2BF709AADB728D85615011675B8E0C67548BDA66F30D28 |
| python.zip | Python.org 3.12.10 Windows embeddable package x64 | 4ACBED6DD1C744B0376E3B1CF57CE906F9DC9E95E68824584C8099A63025A3C3 |

For a fresh build, extract the source archive under build\base with its first directory stripped. Use the driver, third_party and tools/gpu subtrees and the license and notice files. Extract LLVM under build using its original top-level directory, MinGit under build\git, Python under build\python, and both NuGet archives under build in their lowercase package name directories. Copy the four files from the PS4-EDK2 build directory under build using the names above. From the Liverpool directory, apply these patches to the fresh source in order. Skip this step for the existing patched tree.

~~~bat
build\git\cmd\git.exe apply --directory=build/base ps4gpu/ps4-liverpool.patch
build\git\cmd\git.exe apply --directory=build/base native/telemetry.patch native/adl.patch
~~~

Run patch commands from the repository root. Git can silently skip a patch when `-C` enters an ignored source directory inside the parent checkout. The explicit `--directory` prefix applies the paths under the intended source tree. The checked-in ps4gpu/ps4-liverpool.patch matches the patch in the immutable v1.0.4 Windows driver archive. Its SHA-256 is 8AC70A8CCC3330FA17512D25A48E08451540266EF0180E96000E97817A880177. Run build/python/python.exe native/test-source-patch.py to exercise the nested-checkout case without changing the build sources.

The native build script derives the file list and kernel flags from the pinned build.sh. The architecture is x64 Windows MSVC. The kernel uses the retail firmware path. No raw debug escapes or development kit firmware are enabled. The production ADL builds do not contain the test hooks. All models use rebuilt RADV and RadeonSI binaries for x64 and WOW64. The router, DXVK and x64 vkd3d-proton inputs come from the pinned sibling kit. See ps4gpu/licenses/SOURCES.txt for the component revisions.

## Preparing RADV for all models

Extract [Mesa](https://codeload.github.com/NarYuki/mesa-amdgpu-wddm/tar.gz/d965c98c4d81e6a31d9b2aa25e5322b278637e85) into build/mesa-pro/mesa with its first directory stripped. The archive SHA-256 is 220F7D7D328B31A49AE1A63A8C0E489E5335F60FFD4F1E6454942AC9F8BA3630. Save the [retail microcode patch](https://raw.githubusercontent.com/NarYuki/PS4-EDK2/v1.0.4/windows/ps4gpu/umd/patches-radv5/0001-Liverpool-retail-CP-microcode.patch) to build/mesa-pro/retail.patch. Its SHA-256 is 6C0A609C93EA4875B4402C6F26FF3F3D1A6DF6E89B5373F33A4CF9034DDCAFAA.

~~~bat
build/git/cmd/git.exe apply --directory=build/mesa-pro/mesa build/mesa-pro/retail.patch
build/git/cmd/git.exe apply --directory=build/mesa-pro/mesa native/gladius-radv.patch
~~~

- Place the tools directory of the NuGet x64 Python 3.12.10 package at build/mesa-pro/tools. Install meson==1.13.1, ninja==1.13.2, Mako, MarkupSafe, PyYAML, packaging and ply there using pip. Place glslangValidator.exe from the Windows x64 glslang 16.7.0 distribution under tools/Scripts.
- In the LLVM bin directory provide copies of clang-23.exe as clang-cl.exe and ld.lld.exe as lld-link.exe if needed. In mesa/subprojects/packagecache place zlib-1.3.1.tar.gz and zlib_1.3.1-1_patch.zip using the URLs and digests in mesa/subprojects/zlib.wrap. Extract DirectX-Headers v1.619.1 to mesa/subprojects/DirectX-Headers-1.0.
- The RADV build runs a simulated device test. The same x64 output supplies vulkan_radeon.dll and amdgpu_wddm_radv_d3d11.dll in Gladius/9924/Render. The Pro kernel build uses native/render.py to generate a separate tree in build/pro3d. The changes in gladius3d.patch are incremental to family.patch.

## OpenGL and window bridge

Use a separate tree for the WGL and D3D10 targets. The RADV checkout lacks this WDDM frontend. Use a build root without spaces. Prepare the RADV tools and subprojects above, then do the following.

1. Extract [Mesa RadeonSI](https://codeload.github.com/NarYuki/mesa-amdgpu-wddm/tar.gz/111d2238eb769932759cdaa30bd2829f10f076d5) into build/gl7/mesa with the first directory stripped. SHA-256 is 7A7FB766B4B9AEC47D72FB610D4238288C0204A604B0431D78B489F1E78FD653. Use the same DirectX-Headers-1.0 and packagecache directories under mesa/subprojects as the RADV tree.
2. Extract [WinFlexBison 2.5.26](https://github.com/lexxmark/winflexbison/releases/download/v2.5.26/win_flex_bison-2.5.26.zip) into build/gl7/flex. SHA-256 is D6B348E63EF2A1101298ACE92F70DB4CE917AF9AC85AFD4E822BEA9AA7F9E18A.
3. Save [the upstream intrinsic shim](https://raw.githubusercontent.com/NarYuki/PS4-EDK2/v1.0.4/windows/ps4gpu/umd/compat/clangcl-msvc-intrin.h) as build/gl7/clangcl-msvc-intrin.h. SHA-256 is 08DA17066E4C187FE8932719993CD927AE86AAA380006B204153A75B1495463F.
4. Run the following once from the root. The patch uses the same Pro shader-engine checks as the RADV build. See the upstream [build-gl.sh](https://github.com/NarYuki/PS4-EDK2/blob/v1.0.4/windows/ps4gpu/umd/build-gl.sh) and [Mesa sources](https://github.com/NarYuki/mesa-amdgpu-wddm/tree/111d2238eb769932759cdaa30bd2829f10f076d5/src/gallium/targets/wgl).

~~~bat
build/git/cmd/git.exe apply --directory=build/gl7/mesa native/gladius-gl.patch
native\gl.cmd
~~~

The result includes ps4gpu_gl.dll and bc250d3d_radeonsi.dll under build/gl7/out64/src/gallium/targets. The hosted caps test uses the compiled Mesa parser. The render package checks validate the actual DLL hashes and exports. The optional libgl-gdi/opengl32.dll and wgl/ps4gpu_gl.dll form a matched CPU-only pair. The OpenGL build runs bootstrap, context, shader, pixel, pacing and swap checks in an isolated folder. The RADV build runs the Win32 WSI harness. Both builds use the pinned sources above.

Build.cmd and CMake require the Vulkan headers at build/mesa-pro/mesa/include. The Windows loader is resolved dynamically for standalone Vulkan. The panel self-test uses a development machine with OpenGL 2.0 or newer, a Vulkan-capable GPU and x64 system loader, D3D11 FL11, D3D12, WARP and both architectures of the installed graphics runtimes. Hardware checks reject an unrelated PC GPU when running in PS4 mode.

After Build.cmd and the Pro WDDM build, run build/python/python.exe native/compat.py for Liverpool-Software-OpenGL-x64-v0.9.0.zip. It verifies the WGL binary against the Pro package and runs both extracted SoftGL tests. No installation is performed.

## Private test runtimes

Use native/loader.py for the two pinned Khronos source archives and SHA-256 values. Save them under build/loader as Vulkan-Headers.tar.gz and Vulkan-Loader.tar.gz. In the x64 VS developer prompt run native/loader.cmd and native/loader32.cmd with CMake and Ninja available. The build checks native/loader_hash.h and native/loader_hash32.h. Review changes before using --update-pin with a different toolchain. If the loader changes, update the SHA-256 in src/Library.cs after review. native/panel-assets.py compares it against native/loader_hash.h before staging. Run build/python/python.exe native/loader_test.py --gpu from an x64 developer prompt and repeat with --wow from an x86 developer prompt for system and private loader tests, simulated errors 126 and 193, and an altered package test.

Build.cmd compiles the x64 SoftGL test, stages the private loader and CPU renderer with native/panel-assets.py, and embeds build/softgl.sha256 in the launcher. Run Build.cmd before configuring the alternate CMake panel to include the software catalog. For distribution, keep Panel/Vulkan and the separate SoftwareGL folder in their original locations. Never install these test files as a system runtime.

## Build and signing on an x64 development machine

Use the pinned inputs above. Prepare the sibling release, original Fat and Slim user-mode files and both Mesa source trees first. Run these commands in a VS 2022 x64 developer prompt from the source root. Liverpool.proj drives the same Python overlays and WDK/LLVM compiler flags as the manual build below.

~~~bat
native\loader.cmd
native\loader32.cmd
msbuild Liverpool.proj /t:Build
msbuild Liverpool.proj /t:Check
cmake -S . -B build/cmake-panel -G "Visual Studio 17 2022" -A x64
cmake --build build/cmake-panel --config Release --target Panel FrameTest
build\cmake-panel\Release\FrameTest.exe
start /wait "" Panel\Liverpool.exe --self-test build\checks.log
start /wait "" Panel\Compact.exe --self-test
build\python\python.exe native\kit.py
build\python\python.exe native\pro-kit.py
~~~

Run the Check target before creating the archives. It builds both test-umd executables used by the packaging checks. Build.cmd also requires the x86 MSVC tools. The GL and RADV scripts stage native/ps4_frame_channel.h into each Mesa checkout. The checked-in shader headers are sufficient for distribution. Use the Shaders target to regenerate them on the build machine.

The CMake step is an alternate panel build and a frame-capture test. For distribution use Build.cmd or the MSBuild Build target. These also compile the Pro-only compact binary. FrameTest opens an off-screen D3D swap chain on the development PC and attempts a temporary ETW session. The panel self-tests are for a development PC without a PS4 GPU. Copy both CMake application files beside the matching kit before testing the full panel there. Catalog payloads only after completing all three kernel builds. Keep the stage-script hashes in Driver.cs synchronized when editing those scripts.

The Check target invokes native/verify.ps1. This stages hash-verified files in fresh build/wdk-* subdirectories, runs InfVerif and builds unsigned catalogs using Inf2Cat /os:10_X64,10_CO_X64,10_NI_X64 /uselocaltime. Default WDK tools version is 10.0.22621.0. Inf2Cat signability is separate from production signing. The installer uses its existing local test certificate and PowerShell catalog workflow. No private keys are in either ZIP.

On a dedicated console test installation only, keep a recovery boot route and any BitLocker recovery key available. In an elevated command prompt inspect bcdedit /enum {current}. If permitted by your boot policy, run bcdedit /set {current} testsigning on and restart. Verify Test Mode in the panel. If boot policy blocks the change, stop. After reverting to a signed working display driver, run bcdedit /set {current} testsigning off and restart. These commands change system trust on that boot entry. The panel never changes boot policy. The test certificate can remain trusted after removal.

## Acceleration test kit

Use the original supplied release directory as the sibling PS4-Windows-Drivers folder. Keep its original graphics DLLs, manifests, INF, licenses and scripts intact. The new source overlays are generated from the local patched base in build/family/source and build/pro/source. Neither overlay is applied to the shared base. The two .patch files document the resulting changes alongside ps4_model.h, ps4_start.h and gladius_probe.h. Gladius also uses gladius_packets.h for SDMA packet construction and gladius_sdma.h for the optional SDMA0 engine, transfer checks and CPU fallback. The panel requires MSVC Build Tools 2022, Windows SDK and .NET Framework 4.8.

~~~bat
build\python\python.exe native\build.py --family
build\python\python.exe native\build.py --gladius
native\radv.cmd
native\radv32.cmd
native\gl.cmd
native\gl32.cmd
native\loader.cmd
native\loader32.cmd
build\python\python.exe native\build.py --pro3d
build\python\python.exe native\catalog.py
Build.cmd
build\python\python.exe native\test-models.py
native\test.cmd
build\python\python.exe native\kit.py
~~~

Run native/test-models.py before the panel tests and write the panel log inside build to include the native startup record compatibility test. The optional portable output is Liverpool-v0.9.4-test.1.zip. The public installer ZIP has a different layout and is built with setup/build.py. The Pro-only ZIP filters the embedded manifest to the two 9924 drivers. Run native/test-stage-plan.ps1 -ProKit with its extracted path. Check both panels and the isolated CPU renderer from their extracted folders.

For the 0.9.4 regressions, run native/test-source-patch.py, native/test-sdma.py, native/test-lifecycle.py and native/test-visibility.py after preparing their generated inputs. Run native/test-game-launch.ps1 and native/test-collect-startup.ps1 in Windows PowerShell 5.1. native/test.cmd builds the strict D3D12 pattern checker and D3D9 pixel checker fixtures. Build.cmd compiles the x86 and x64 native helpers with the current Dx9Test export. The panel self-test runs D3D9 host draws in both architectures and rejects a development GPU in console mode. None of these tests installs a display driver.

The read-only collector native/collect-startup.ps1 is included with the installer and portable source kit. In ordinary Windows or Safe Mode, run it before removing a failed console driver. It can preserve startup receipts and recent event metadata when the GUI is unavailable. Missing evidence stays unavailable. Historical receipts cannot prove a successful current boot. See [INSTALL.md](../INSTALL.md) and the [0.9.4 validation record](../docs/VALIDATION-0.9.4.md). Physical Pro freeze, Slim game crash and D3D12 readback validation remain required.

The panel's --self-test option takes a log path and exercises simulated console selection and host D3D11. Use it only on a development PC without a PS4 GPU. The PowerShell signing and stage tests are mocks. The test-models.py script also builds test-engine.c with the generated startup code and simulated device calls. It checks the shared engine sequence and the Pro preflight for missing or malformed counters, changed requests, missing interrupts and incompatible scanout. It exercises arm write and flush errors, mapping failures, every engine step and teardown. The same script builds test-gladius.c. It simulates register access, video memory, overlapping moves, fills, failed readback and timeouts. Simulations cannot verify engine behavior or performance on a PS4 Pro. The Pro display-only INF passed the WDK isolation check. Verification of each WDDM INF reported two legacy AddReg warnings for the shared graphics router.
