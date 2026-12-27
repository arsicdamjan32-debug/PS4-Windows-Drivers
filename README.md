# PS4 Windows Drivers

**Liverpool v0.9.0 experimental drivers and control panel for PS4 Fat, Slim and Pro**

Liverpool is a community Windows graphics project for consoles booting [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects the graphics device, checks driver startup and lets you test each graphics API before launching a game. This project ships no AMD Software Adrenalin application or console firmware.

## Windows x64 downloads

Choose **one** driver ZIP. Extract the entire archive to a fresh folder and open **Panel/Liverpool.exe**. GitHub's automatic source archives omit the compiled drivers.

| Hardware | Complete kit | Release notes and SHA-256 |
|---|---|---|
| PS4 Pro CUH-7xxx only | [Pro-only ZIP, 64.7 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.0-pro.1/Liverpool-PS4-Pro-ONLY-v0.9.0-pro.1.zip) | [v0.9.0-pro.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.9.0-pro.1) |
| PS4 Fat, Slim or Pro | [All-model ZIP, 130.6 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.0-test.1/Liverpool-v0.9.0-test.1.zip) | [v0.9.0-test.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.9.0-test.1) |

> [!WARNING]
> **This build has not been validated on a physical PS4.** Experimental drivers can freeze Windows or leave HDMI blank. Back up Windows and prepare a recovery USB with Safe Mode access. Review the [Pro guide](PS4-PRO.md) or [all-model guide](ACCELERATION.md) before changing an installed driver. Installation requires Test Mode and can leave a trusted local certificate after removal.

## Already seeing Requested 8?

A saved Stage 8 request alone cannot confirm GPU acceleration. Open **Home > GPU setup** and **Graphics Tests > Startup details**, then save a report. Do not submit another request or restart repeatedly.

- **Updating an older ps4gpu installation** — Select **Return to Stage 0** if needed. Restart once when prompted, wait two minutes, refresh, and confirm a stable desktop before using **Update driver**. Keep the guard intact. The panel can inspect older Pro versions 1.1.0.5 through 1.1.0.7.
- **Clean installation** — Eligible consoles can opt into **Install + Stage 8**. A queue can be confirmed during the first session. Follow the panel instructions and check the desktop before each requested restart. Stop on missing evidence or a failed step.
- **Live WDDM Stage 8 / D0** — Run **Draw test** and **Run GPU tests**. Use **Run x86** for 32-bit games. For Geometry Dash, check OpenGL and the actual game executable in **Check game**. Save **Last launch** if it exits. Game compatibility remains unverified.

## Model support

| Console | PCI ID | Package | Intended use |
|---|---|---|---|
| Fat CUH-10xx or 11xx | 1002:9920 | ps4gpu 1.0.13.0 | Display and optional WDDM test |
| Fat CUH-12xx | 1002:9922 | ps4gpu 1.0.13.0 | Display and optional WDDM test |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.13.0 | Display and optional WDDM test |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.11 | Display only, optional one-start SDMA copy test |
| Pro CUH-7xxx | 1002:9924 | ps4gpu 1.1.0.8 | Experimental WDDM test |

## Changes since the 0.8.3 releases

- The WDDM packages include **OpenGL and Vulkan for x64 and x86**, Direct3D 9/11 via DXVK, and **x64 Direct3D 12** via vkd3d-proton. The graphics probes check drawing, readback and presentation. There is no x86 D3D12 package.
- The drivers check the firmware handoff, batch partial display updates, bound copy waits and track startup, interrupt and presentation counters. Desktop diagnostics distinguish nominal modes, compositor activity and display events. The Pro desktop uses CPU composition by default. A GPU preference is available after a successful startup and checks.
- Game profiles include individual OpenGL and Vulkan presentation settings. **CPU > Clocks** offers frequency estimates and an optional temporary system-wide AC plan. The Pro 2,100 MHz setting is a ceiling subject to Windows and firmware limits. **Cooling** can read a saved ps4setup.nv copy. Fan changes still require firmware setup.
- Use **Ctrl+Shift+O** for the HUD, **Ctrl+Shift+M** for layout and budget, and **Ctrl+Shift+L** for CSV logging. The panel can collect WGL and Vulkan presents directly, with ETW as a fallback. P95 and P99 frame times help identify stutter.

Both kits include an optional CPU OpenGL test. A [standalone x64 comparison](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.9.0-test.1/Liverpool-Software-OpenGL-x64-v0.9.0.zip) is available separately. Keep these libraries out of Windows system folders.

## Requirements and testing

Use a working 42EDK II installation of x64 Windows 10 build 19041 or later or Windows 11. The full panel requires .NET Framework 4.8, and installation needs Windows PowerShell and signing components. **Panel/Compact.exe** is a native, limited launcher for minimal images. It cannot install drivers.

See the [installation and recovery instructions](ACCELERATION.md), [build and signing instructions](native/SOURCES.md), [engineering review and hardware checklist](ENGINEERING.md), [changes since 0.8.3](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/compare/v0.8.3-test.1...v0.9.0-test.1) and [previous releases](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases). Host tests and simulated devices cannot verify PS4 HDMI timing, acceleration, frame rates or game launches.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the upstream libraries. See [build inputs](native/SOURCES.md) for the rebuilt Mesa components. The [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.9.0-test.1) includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
