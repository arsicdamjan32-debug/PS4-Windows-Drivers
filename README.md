# PS4 Windows Drivers

**Liverpool v0.8.4 development build for PS4 Fat, Slim and Pro**

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects the console model and offers the matching driver, game profiles, graphics tests and diagnostic reports.

The development build updates the display drivers on all models and offers Install + Stage 8 on eligible Pro consoles. The new panel distinguishes a saved Stage 8 request from a confirmed queue and a live GPU. Hardware acceleration and game compatibility still need console testing.

## Previous v0.8.3 downloads for Windows x64

These download links are for the previous build. Choose one complete ZIP and follow its included setup guide.

| Console | Download | Release notes and checksums |
| --- | --- | --- |
| PS4 Pro (CUH-7xxx) | [Pro-only ZIP, 33.1 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.3-pro.1/Liverpool-PS4-Pro-ONLY-v0.8.3-pro.1.zip) | [v0.8.3-pro.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.3-pro.1) |
| PS4 Fat, Slim or Pro | [All-model ZIP, 101.4 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.3-test.1/Liverpool-v0.8.3-test.1.zip) | [v0.8.3-test.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.3-test.1) |

**Already seeing Requested 8 on Pro?** The previous panel shows your saved choice. Extract the new kit and open **Panel/Liverpool.exe** to check **Graphics Tests > Startup details**. The development panel can also check ps4gpu 1.1.0.5 and 1.1.0.6 without reinstalling. Do not repeat an outstanding request. Follow the [Pro startup and recovery guide](PS4-PRO.md#checking-an-existing-installation). Return to **Stage 0**, restart and confirm a stable desktop before updating an existing WDDM driver.

See the [all-model guide](ACCELERATION.md), [build instructions](native/SOURCES.md) and [driver audit](ENGINEERING.md).

Both kits include a CPU OpenGL test. The optional [standalone software OpenGL x64 ZIP](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.3-test.1/Liverpool-Software-OpenGL-x64-v0.8.3.zip) provides the same test separately. Extract it to its own folder and follow README.txt. GitHub's automatic source archives omit the compiled drivers.

> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support in v0.8.4

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.12.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.12.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.12.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.10 | 1080p display and optional SDMA test for desktop moves and fills |
| Pro CUH-7xxx (opt-in) | 1002:9924 | ps4gpu 1.1.0.7 | Experimental x64 D3D11 via DXVK and RADV, Vulkan and OpenGL |

The Pro display driver remains the default. The optional 3D package targets 64-bit Direct3D 11, Vulkan and OpenGL. There is no Pro hardware path here for 32-bit applications or Direct3D 12. The kit does not include AMD Software Adrenalin or firmware.

## Changes in v0.8.4

- **Home > GPU setup** shows firmware, Windows device status, startup progress and the next action. **Install + Stage 8** can save the request on a verified first Pro installation. An existing WDDM installation uses a confirmed Stage 0 desktop before an update. Only restart a second time when the panel confirms a stable queue.
- **CPU > Test settings** checks priority, boost, power preference and affinity on a child process. A supported GPU driver is optional for this test. [Simulated CPU preview](docs/previews/cpu-v0.8.4.png)
- **Ctrl+Shift+O** toggles the FPS overlay, **Ctrl+Shift+M** opens its settings and **Ctrl+Shift+L** controls CSV. WDDM presents can supply frame timing for games that skip DXGI. [Simulated HUD preview](docs/previews/hud-v0.8.4.png)
- **Cooling** provides a reference curve, sensor readings when available and the firmware fan test guide. Change real fan settings in 42EDK II Setup.
- The drivers validate SDMA copy ranges, improve partial screen updates and limit stalled fence waits. The Pro desktop still defaults to CPU composition. No console performance results are available yet.

## Changes in v0.8.3

- A fresh eligible Pro installation offers the 3D package during setup. The driver still starts in display mode. Reopen the panel after restarting to continue. The driver checks for a confirmed desktop before queuing full WDDM.
- **Home** distinguishes a saved request, a queued start and live Stage 8. **Graphics Tests** checks OpenGL, Vulkan and Direct3D 11 independently. The four named game presets now require a matching PS4 GPU test before launching x64 games. Games can still choose a different renderer.
- **Performance** shows Game 3D for the launched process when Windows provides matching engine counters. **CPU** offers per-model scheduling preferences with per-game overrides. View the simulated [Graphics](docs/previews/graphics-v0.8.3.png) and [CPU](docs/previews/cpu-v0.8.3.png) screens.
- The display drivers use aligned stores for more rectangles and combine packed scanout rows into a single copy. Console performance remains unmeasured. Pro desktop composition still uses the CPU by default.

## Changes in v0.8.2

- The Pro kernel checks the crash counter, interrupts, display timing and inherited framebuffer before queuing Stage 8. The panel separates pending requests, confirmed starts, live state and hardware graphics tests.
- **Gaming > Advisors** explains the current startup and graphics results. Press **Ctrl+K** to search the redesigned panel. The [Graphics](docs/previews/graphics-v0.8.2.png) and [Advisors](docs/previews/advisors-v0.8.2.png) previews use simulated console data.
- Direct3D recognizes Microsoft Basic Render Driver as software. Vulkan diagnostics separate a missing runtime from device enumeration failures.
- **Gaming > Games > Check game > Use CPU OpenGL** offers an optional comparison for trusted x64 games that permit local libraries. Two verified DLLs stay in the game folder and can affect other applications there. After testing, close the game and choose **Undo CPU OpenGL**. Skip this option for games with anti-cheat or integrity checks.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Extract one complete kit to a new directory. Keep the included folders together.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **System > Driver health > Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Pro, verify a stable desktop for two minutes and save a report before following the [optional Pro 3D test](ACCELERATION.md#optional-pro-3d-test) or [2D test](ACCELERATION.md#optional-pro-2d-test). On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

Development tests cover desktop OpenGL, Vulkan transfer, D3D11 and software rendering, model selection, SDMA locking and simulated startup failures. Console installation, HDMI behavior, actual game startup and performance remain unverified.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the original Fat and Slim Mesa, DXVK and vkd3d-proton components. The [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.3-test.1) includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
