# PS4 Windows Drivers

## Liverpool Graphics 0.9.5 prerelease

**0.9.5-test.1** is a Windows x64 prerelease for PS4 Fat, Slim and Pro. It corrects startup-confirmation error handling, guard retention through stop, graphics-fence teardown ordering, overlapping Pro 2D requests and recovery launchers. Error details are selectable and scrollable. Runtime details now show known graphics overrides without exposing their values. The read-only collector includes a shutdown and reboot timeline.

The latest reported Pro symptom is complete console power-off during full-WDDM startup. Its cause remains open. The supplied Slim CUH-2215B report describes recovered resets with upstream ps4gpu 1.0.2.0. Local version numbers do not establish a fix or upstream source ancestry. That failure also remains unverified on this build. No physical console acceptance is claimed. See [the verification record](docs/VALIDATION-0.9.5.md) and [exact changed-file list](docs/CHANGES-0.9.5.md).

Liverpool is a community Windows graphics project for consoles booting [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects the graphics device, checks driver startup and lets you test each graphics API before launching a game. This project ships no AMD Software Adrenalin application or console firmware.

## Windows x64 downloads

> [!WARNING]
> **This build has not been validated on a physical PS4.** Experimental drivers can freeze Windows or leave HDMI blank. Back up Windows and prepare a recovery USB with Safe Mode access. Review the [Pro guide](PS4-PRO.md) or [all-model guide](ACCELERATION.md) before changing an installed driver. Driver installation requires Test Mode and can leave a trusted local certificate after removal.

**[Download the Windows installer](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.5-test.1/Liverpool-Setup-v0.9.5-x64.exe)** · [ZIP containing the same EXE](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.5-test.1/Liverpool-Setup-v0.9.5-x64.zip) · [Release notes and SHA-256](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.9.5-test.1)

One installer covers all three models. Exit any running copy of Liverpool, run the EXE, keep the desktop shortcut selected and click **Install**. On a detected console, **Finish** opens **GPU setup** for a separate driver confirmation. The panel also works in offline mode on a PC. The installer is unsigned.

### Saw “Setup returned 1” in an earlier version?

Update the panel first. Leave your current driver installed. Open **Home > GPU setup**, keep the desktop active for two minutes, refresh and choose **Save report**. The panel now distinguishes a successful Windows installation from an incomplete Stage 8 request. If a previous Stage 8 attempt failed, follow the [recovery instructions](INSTALL.md#if-an-earlier-panel-showed-setup-returned-1) before restarting.

![GPU setup showing a running display driver and an unfinished Stage 8 attempt on a simulated PS4 Pro](docs/previews/recovery-v0.9.3.png)

### Using the panel

- **Left-click the tray icon once** to reopen the panel. The desktop shortcut restores the same window. Right-click for profiles, GPU setup or Exit. Starting in the tray at sign-in is optional.
- Rerun Setup to repair packaged files or change shortcuts. **Settings > Apps** removes the app and its shortcuts. Game profiles, any installed drivers and local test certificates stay in place.
- Version 0.9.5 includes three rebuilt kernel drivers and current native panel helpers. It retains the dedicated D3D9 test and adds clearer startup and runtime diagnostics. The reported Pro power-off, Slim resets, game crashes and D3D12 readback failure still require console testing.

Read the [installation guide](INSTALL.md) for Compact mode, updates and removal. The same prerelease includes the [all-model portable kit](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.5-test.1/Liverpool-v0.9.5-test.1.zip), the [optional Pro-only kit](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.5-test.1/Liverpool-PS4-Pro-ONLY-v0.9.5-pro.1.zip) and a complete tracked-source ZIP. GitHub's automatic source archives omit the compiled drivers.

## Already seeing Requested 8?

A saved Stage 8 request alone cannot confirm GPU acceleration. Open **Home > GPU setup** and **Graphics Tests > Startup details**, then save a report. Do not submit another request or restart repeatedly.

- **Updating an older ps4gpu installation** — Select **Return to Stage 0** if needed. Restart once when prompted, wait two minutes, refresh, and confirm a stable desktop before using **Update driver**. Keep the guard intact. The panel can inspect older Pro versions 1.1.0.5 through 1.1.0.8.
- **Clean installation** — Eligible consoles can opt into **Install + Stage 8**. A queue can be confirmed during the first session. Follow the panel instructions and check the desktop before each requested restart. Stop on missing evidence or a failed step.
- **Live WDDM Stage 8 / D0** — Run **Draw test** and **Run GPU tests**. Use **Run x86** for 32-bit games. For Geometry Dash, check OpenGL and the actual game executable in **Check game**. Save **Last launch** if it exits. Game compatibility remains unverified.

## Model support

| Console | PCI ID | Package | Intended use |
|---|---|---|---|
| Fat CUH-10xx or 11xx | 1002:9920 | ps4gpu 1.0.16.0 | Display and optional WDDM test |
| Fat CUH-12xx | 1002:9922 | ps4gpu 1.0.16.0 | Display and optional WDDM test |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.16.0 | Display and optional WDDM test |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.14 | Display only, optional one-start SDMA copy test |
| Pro CUH-7xxx | 1002:9924 | ps4gpu 1.1.0.11 | Experimental WDDM test |

## What changed in 0.9.5

- **Startup guards** retain a failed confirmation through orderly stop and report registry persistence failures.
- **Teardown** issues the existing GFX halt operations before shared-fence release. Actual halt completion still requires a hardware trace.
- **Recovery UI** prioritizes current startup failures, exposes selectable installation errors and prevents overlapping Pro display-copy requests.
- **Runtime details** shows known graphics override names and set/unset state without values. The read-only collector merges a bounded UTC shutdown and recovery timeline.
- **Installation helpers** validate stage input, wait for elevation and preserve child exit codes. Ambiguous driver-removal inventories fail before changes.

The final installer passes first install, repair, Compact fallback, corruption rejection, restore and removal checks on the development PC. The panel passes 1,083 checks. These results do not establish PS4 acceleration or game compatibility. Renderer engine binaries remain unchanged.

## What changed in 0.9.4

- **Display safety** gates scanout copies and flips on visibility, active mode and power state. Hidden surfaces can still receive rendering. Blanking waits for copy exclusion and rejects unresolved DMA. These are regression-tested changes with no measured console performance gain.
- **Direct3D 9** has its own x64 and x86 HAL draw, pixel readback and presentation test. A game importing d3d9.dll uses that test before a verified launch. A D3D11 or WARP result cannot establish D3D9 support. The test uses the installed Windows route and reports an unsupported route as a failure.
- **D3D12 diagnostics** retain exact pixel checks and report expected and actual RGBA values, mismatch counts and affected rows. Corrupt or stale readback still fails. This update does not establish that the reported Slim D3D12 corruption is fixed.
- **Installer builds** rebuild both native panel DLLs and the x86 probe. Packaging rejects old helpers missing the current API. Mesa, DXVK and vkd3d-proton engine binaries remain pinned to the original 0.9.0 kit.
- **Black-screen recovery evidence** can be collected from Safe Mode with the bundled [read-only script](native/collect-startup.ps1). It summarizes startup receipts and event metadata without changing a driver, registry value or boot setting.

### Reports still requiring console verification

[Issue 1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/1) reports a launch-model Pro freezing on a black screen. [Issue 2](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/2) reports Slim games stopping after launch and a D3D12 pixel mismatch. Its selected game, pes2014.exe, is a 32-bit D3D9 program. The reported x64 OpenGL, Vulkan and D3D11 passes do not verify that game. Neither issue is considered resolved by host tests. See the [0.9.4 verification record](docs/VALIDATION-0.9.4.md) and [recovery instructions](INSTALL.md).

## What changed in 0.9.3

- **Display** now tracks new primary updates even when they reuse the same address. Earlier versions could delay updates by up to 250 ms. This change does not establish the actual HDMI refresh rate or a measured FPS improvement.
- **GPU setup** separates a saved request, a queued restart, a running WDDM driver and a successful draw. Recovery keeps the boot guard in place. If the Pro display copy test reports state 9, save a report and stop testing.
- **CPU > Live** shows logical processor history. **Changes / Restore** lists temporary settings. For an interrupted session, reopen the panel to check the pending plan restore before removal. Auto-recovery pauses profiles and keeps their saved settings.
- **CPU > Test** records 20, 60 or 180 seconds of gameplay. Repeat the same scene with the same settings for comparison. **Ctrl+Shift+K** marks a slowdown. **Advanced** opens a saved capture without applying its settings. CSV recording uses a bounded queue and reports dropped rows.

![Frame analysis on simulated input](docs/previews/frame-v0.9.3.png)

[Core history](docs/previews/cores-v0.9.3.png) and [HUD options](docs/previews/hud-v0.9.3.png) show the earlier panel with test data. The [0.9.3 verification record](docs/VALIDATION-0.9.3.md) is retained as history.

## Graphics routes and controls

- The WDDM packages include **OpenGL and Vulkan for x64 and x86**, Direct3D translation engines and **x64 Direct3D 12** via vkd3d-proton. Run the matching architecture's API probe to check the actual installed route. D3D9 now has a dedicated test. A listed component or registration cannot establish game compatibility. There is no x86 D3D12 package.
- The drivers check the firmware handoff, batch partial display updates, bound copy waits and track startup, interrupt and presentation counters. Desktop diagnostics distinguish nominal modes, compositor activity and display events. The Pro desktop uses CPU composition by default. A GPU preference is available after a successful startup and checks.
- Game profiles include individual OpenGL and Vulkan presentation settings. **CPU > Clocks** offers frequency estimates and a temporary choice of an existing Windows plan on AC. That choice affects the whole system. Actual clocks stay under Windows and firmware control. **Cooling** can read a saved ps4setup.nv copy. Fan changes still require firmware setup.
- Use **Ctrl+Shift+O** for the HUD, **Ctrl+Shift+M** for layout and budget, and **Ctrl+Shift+L** for CSV logging. The panel can collect WGL and Vulkan presents directly, with ETW as a fallback. P95 and P99 frame times help identify stutter.

The package includes an optional CPU OpenGL test. A [standalone x64 comparison](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.0-test.1/Liverpool-Software-OpenGL-x64-v0.9.0.zip) is available separately. Keep these libraries out of Windows system folders.

## Requirements and testing

Use a working 42EDK II installation of x64 Windows 10 build 19041 or later or Windows 11. The full panel requires .NET Framework 4.8, and driver installation needs Windows PowerShell and signing components. **Panel/Compact.exe** is a native, limited launcher for minimal images. It cannot install drivers.

See the [installation and recovery instructions](ACCELERATION.md), [build and signing instructions](native/SOURCES.md), [engineering review and hardware checklist](ENGINEERING.md), [changes since 0.9.4](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/compare/v0.9.4-test.1...v0.9.5-test.1) and [previous releases](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases). Host tests and simulated devices cannot verify PS4 HDMI timing, acceleration, frame rates or game launches.

## Source and credits

- [Control panel](src) and [installer build instructions](setup) cover the Windows application, device detection and native setup wizard.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the upstream libraries. See [build inputs](native/SOURCES.md) for the rebuilt Mesa components. The [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.9.5-test.1) includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
