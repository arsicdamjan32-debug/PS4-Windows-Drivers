# PS4 Windows Drivers

**Liverpool v0.8.2 prerelease for PS4 Fat, Slim and Pro**

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects the console model and offers the matching driver, game profiles, graphics tests and diagnostic reports.

This release updates the **optional Pro 3D driver to ps4gpu 1.1.0.5**. The Pro display-only driver and Fat and Slim drivers are unchanged. You can try the new panel and software OpenGL comparison with your current driver.

## Download v0.8.2 for Windows x64

Choose one complete driver ZIP. Each includes the launcher and a setup guide.

| Console | Download | Release notes and checksums |
| --- | --- | --- |
| PS4 Pro (CUH-7xxx) | [Pro-only ZIP, 33.1 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.2-pro.1/Liverpool-PS4-Pro-ONLY-v0.8.2-pro.1.zip) | [v0.8.2-pro.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.2-pro.1) |
| PS4 Fat, Slim or Pro | [All-model ZIP, 101.4 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.2-test.1/Liverpool-v0.8.2-test.1.zip) | [v0.8.2-test.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.2-test.1) |

**Pro users with ps4gpu 1.1.0.4 and Requested 8** should read the [Pro upgrade guide](PS4-PRO.md#checking-an-existing-installation). For a driver update, choose **Stage 0**, restart and confirm a stable desktop before choosing **Update driver**. A saved Stage 8 request alone does not indicate hardware acceleration. Never repeat an outstanding request or clear a crash guard manually.

See the [all-model guide](ACCELERATION.md), [build instructions](native/SOURCES.md) and [driver audit](ENGINEERING.md).

Both kits include a CPU OpenGL test. The optional [standalone software OpenGL x64 ZIP](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.2-test.1/Liverpool-Software-OpenGL-x64-v0.8.2.zip) provides the same test separately. Extract it to its own folder and follow README.txt. GitHub's automatic source archives omit the compiled drivers.
> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.10.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.10.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.10.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.8 | 1080p display and optional SDMA test for desktop moves and fills |
| Pro CUH-7xxx (opt-in) | 1002:9924 | ps4gpu 1.1.0.5 | Experimental x64 D3D11 via DXVK and RADV, Vulkan and OpenGL |

The Pro display driver remains the default. The optional 3D package targets 64-bit Direct3D 11, Vulkan and OpenGL. There is no Pro hardware path here for 32-bit applications or Direct3D 12. The kit does not include AMD Software Adrenalin or firmware.

## Changes in v0.8.2

- The Pro kernel checks the crash counter, interrupts, display timing and inherited framebuffer before queuing Stage 8. The panel separates pending requests, confirmed starts, live state and hardware graphics tests.
- **Gaming > Advisors** explains the current startup and graphics results. Press **Ctrl+K** to search the redesigned panel. The [Graphics](docs/previews/graphics-v0.8.2.png) and [Advisors](docs/previews/advisors-v0.8.2.png) previews use simulated console data.
- Direct3D recognizes Microsoft Basic Render Driver as software. Vulkan diagnostics separate a missing runtime from device enumeration failures.
- **Gaming > Games > Check game > Use CPU OpenGL** offers an optional comparison for trusted x64 games that permit local libraries. Two verified DLLs stay in the game folder and can affect other applications there. After testing, close the game and choose **Undo CPU OpenGL**. Skip this option for games with anti-cheat or integrity checks.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Extract **Liverpool-v0.8.2-test.1.zip** or, for PS4 Pro only, **Liverpool-PS4-Pro-ONLY-v0.8.2-pro.1.zip** to a clean directory.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **System > Driver health > Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Pro, verify a stable desktop for two minutes and save a report before following the [optional Pro 3D test](ACCELERATION.md#optional-pro-3d-test) or [2D test](ACCELERATION.md#optional-pro-2d-test). On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

Development tests cover desktop OpenGL, Vulkan transfer, D3D11 and software rendering, model selection, SDMA locking and simulated startup failures. Console installation, HDMI behavior, actual game startup and performance remain unverified.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the original Fat and Slim Mesa, DXVK and vkd3d-proton components. The [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.2-test.1) includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
