# Liverpool 0.9.4 verification record

December 29, 2026 | Windows x64 test release | Fat, Slim and Pro

**Physical console validation remains outstanding.** The reported Pro black-screen freeze, Slim game crashes and Slim D3D12 pixel corruption are unresolved until new console results establish otherwise. Host draws and simulated kernel inputs cannot demonstrate that these reports are fixed.

## Package generations

| Console | PCI ID | Kernel package |
|---|---|---|
| Fat CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.15.0 |
| Fat CUH-12xx | 1002:9922 | ps4gpu 1.0.15.0 |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.15.0 |
| Pro display-only | 1002:9924 | ps4dod 1.0.0.13 |
| Pro WDDM test | 1002:9924 | ps4gpu 1.1.0.10 |

The installer build rebuilds both native panel DLLs, the x86 probe and the managed panel from current source. Mesa, DXVK, vkd3d-proton and private runtime inputs retain their pinned 0.9.0 hashes. The installer replaces the current helper files explicitly and regenerates the x86 component catalog. Old helpers missing Dx9Test or its managed dispatch are rejected. No new kernel IOCTL, firmware command, fan write or forced clock control is introduced. Rendering INF changes are limited to the version and date.

## Completed development checks

The development graphics adapter was an NVIDIA GeForce GTX 1080. No PS4 was connected for these checks. No display driver, trust certificate, boot setting or firmware setting was installed or changed on the development PC.

| Area | Result | Scope |
|---|---|---|
| Three x64 miniports | Built | Separate Fat/Slim, Pro display-only and Pro WDDM outputs |
| WDK package checks | Passed with existing warnings | InfVerif and Inf2Cat for all three packages. Four warning 1304 reports remain for legacy DesktopRouter and AppRouter AddReg entries in the two WDDM INFs. No production signature or WHQL certification. |
| Source patch application | Passed in fixture | Reproduced a successful Git invocation that skipped a nested ignored source tree. Explicit destination application and reverse verification succeeded. |
| Visibility and power handling | Passed in simulation | Hidden primary copies and flips, D1/D2/D3 refusal, revalidation after lock contention, blanking exclusion and unsafe-copy refusal. Hidden D0 VSync remains allowed. |
| Submission and recovery | Passed in simulation | Indirect-buffer length, address range and alignment checks, busy and terminal fences, frame-copy errors and adapter recovery |
| D3D9 native helpers | Built and passed on host | x64 and x86 hardware HAL draws each verified 230,400 pixels and accepted four presents. Both console-mode probes rejected the unrelated host GPU. |
| Game route checks | Passed | 14 extracted-source checks covering D3D9 imports, local overrides, x86 API availability and rejection of software or incomplete results |
| Strict pixel comparison | Passed in CPU fixtures | Exact RGBA mismatches at the reported coordinates, changed frames, padded rows, truncated layouts and overflow rejection. Corrupt pixels continue to fail. |
| Development panel | Passed | 1,012 self-test checks from the source-built panel, including x86 and x64 host API checks. This records the development build separately from packaged-installer verification. |
| Stage and signing plans | Passed with mocks | 227 all-model stage checks, 149 Pro-only checks and signing-plan checks for all three packages. No real driver installation. |
| Installer input validation | Passed | 102 driver manifest entries, three matching miniports and three current native panel helpers. Stale, truncated and wrong-architecture helpers rejected. |
| Read-only recovery collector | Passed in fixtures | 17 checks covering matching device receipts, archived attempts, generation changes, malformed records and redaction |

## Final packaged-installer checks

The private installer and public installer used identical payload manifests. First installation, repair, Compact-mode shortcut selection and restoration each verified 98 of 98 files. A deliberate expected-digest mismatch verified 97 of 98, suppressed the launch option and returned exit code 12. Independent SHA-256 checks succeeded after installation, repair and restoration. Clean uninstall removed all private application files and test shortcuts.

The exact packaged Liverpool.exe passed 1,012 self-tests. Packaged Compact.exe passed its self-test. The separate activation harness passed 22 checks. The private installer uses a separate app ID, no elevation and private shortcut locations. The regular UAC transition and real driver installation still require a console test.

The public EXE archive passed a complete extraction integrity test without running its installer. The ZIP passed CRC checks and contains the same EXE, its checksum, INSTALL.md and THIRD-PARTY.md. The embedded documentation matches current source.

Pinned renderer verification passed for both Fat/Slim and Pro packages, including 14 x86/x64 engine and loader contract checks. Presentation-channel fixtures exercised 1,000,000 concurrent publication attempts in each process architecture, including deliberate backpressure. Cross-bitness consumer fixtures each received 150 target samples, filtered 30 secondary samples and reported zero losses. These checks reused the pinned UMD DLLs and do not constitute a renderer rebuild or a console rendering test.

Use the release's SHA256SUMS.txt for artifact verification. See the [build procedure](../setup/README.md), [release notes](RELEASE-0.9.4.md) and historical [0.9.3 record](VALIDATION-0.9.3.md).


## Evidence from the open reports

| Report | Available evidence | Required console follow-up |
|---|---|---|
| [Pro black-screen freeze, issue 1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/1) | A launch-model USA Pro froze without rebooting. No attached crash dump establishes the failure location. | Recover to Safe Mode, collect startup receipts before removing the failed package, record the exact driver and last engine step. A missing bugcheck is expected to be possible after a hard freeze. |
| [Slim games and D3D12, issue 2](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/2) | CUH-2216A, 1002:9923, Windows 10 build 19041, live Stage 8/D0. The report shows x64 OpenGL, Vulkan and D3D11 passes, D3D12 corruption and a recent pes2014.exe access violation. | Run the current x86 D3D9 test for the actual 32-bit PES executable, then save its launch result and crash evidence. Test each affected game separately. Repeat D3D12 and retain any mismatch report. |

The selected PES executable imports d3d9.dll and legacy runtime libraries. Its reported fault is in pes2014.exe at offset 0xA2DA06. This does not identify the cause or rule out a driver error. The earlier x64 API probes did not exercise its x86 D3D9 path. Version 0.9.4 adds that missing diagnostic and uses it for a verified launch. It does not install a graphics wrapper or runtime automatically.

The D3D12 probe now reports expected and actual RGBA bytes, total mismatching pixels and affected rows. It compares every visible pixel and preserves failures for corruption or stale frames. No tolerance was added to convert the reported mismatch into a pass.

## Before another console run

Back up Windows and prepare a working recovery route. Follow [INSTALL.md](../INSTALL.md) and the [Pro guide](../PS4-PRO.md) or [all-model guide](../ACCELERATION.md). Save reports before changing a working driver. Keep the Stage 8 guard intact. On a failed attempt, confirm a stable Stage 0 desktop before updating or retrying.

For a freeze before the GUI opens, run native/collect-startup.ps1 from the installed package in Windows PowerShell 5.1, using a new output filename in a writable folder. It collects allowlisted historical receipts and recent system-event metadata. It cannot recover a live frozen GPU or establish that the current driver loaded. Review the report before sharing it.

Physical tests must still cover desktop activity, actual HDMI timing, fullscreen transitions, sleep and resume, recovery, x86 and x64 graphics routes, and the affected games on each console model. Fan control stays in firmware. CPU policy choices cannot force a Pro to 2.1 GHz. No FPS improvement or universal game compatibility is claimed.

## Artifact hashes

~~~text
e27cffccb3b34caa7f818e8060594e0ea081442ba6bb15604ea735304c36bdd6  Liverpool-Setup-v0.9.4-x64.exe
3377cd95432f65c61d921918fbd5f0883a6bde2dc9564eb0cd205384d46470fc  Liverpool-Setup-v0.9.4-x64.zip
980f9100171d61c9bdef3b5845e7cecf1348b5b1d31242bc7bffa560dd97a906  vkd3d-proton-source-6e3e7af.zip
~~~

## Exact changed source files

The following 55 files changed from v0.9.3-test.1. Generated executables, kernel binaries and development logs are distributed or retained separately.

- `Gladius/9924/Render/ps4gpu.inf`
- `Gladius/9924/ps4dod.inf`
- `INSTALL.md`
- `PS4-PRO.md`
- `README.md`
- `docs/RELEASE-0.9.4.md`
- `docs/VALIDATION-0.9.4.md`
- `native/SOURCES.md`
- `native/collect-startup.ps1`
- `native/display.py`
- `native/family.patch`
- `native/family.py`
- `native/fences.py`
- `native/gladius.patch`
- `native/kit.py`
- `native/lifecycle.py`
- `native/pro-kit.py`
- `native/render.py`
- `native/test-collect-startup.ps1`
- `native/test-dx9-pixels.cpp`
- `native/test-game-launch.ps1`
- `native/test-lifecycle.c`
- `native/test-lifecycle.py`
- `native/test-pattern-check.cpp`
- `native/test-sdma-blit.c`
- `native/test-sdma-submit.c`
- `native/test-source-patch.py`
- `native/test-stage-plan.ps1`
- `native/test-visibility.c`
- `native/test-visibility.py`
- `native/test.cmd`
- `ps4gpu/ps4gpu.inf`
- `ps4gpu/set-stage.ps1`
- `setup/Liverpool.iss`
- `setup/README.md`
- `setup/RequestSmoke.cs`
- `setup/build.py`
- `setup/test-installer.ps1`
- `setup/test-payload.py`
- `src/Checks.cs`
- `src/ConsoleDevice.cs`
- `src/Driver.cs`
- `src/Dx12Probe.h`
- `src/Dx9Pixels.h`
- `src/Dx9Probe.h`
- `src/Gpu.cpp`
- `src/GraphicsTests.cs`
- `src/Library.cs`
- `src/OpenGL.cs`
- `src/Panel.cs`
- `src/PatternCheck.h`
- `src/ProbeNative.cs`
- `src/SetupProbe.cs`
- `src/Shell.cs`
- `src/payload.sha256`
