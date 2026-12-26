# PS4 Windows Drivers

**Liverpool v0.8.2 development source for PS4 Fat, Slim and Pro**

This branch contains the optional Pro ps4gpu 1.1.0.5 kernel update, stricter Stage 8 startup checks, Gaming Advisors, settings search and an opt-in, reversible CPU OpenGL comparison for compatible x64 games. The Pro display-only and Fat and Slim driver versions are unchanged. No PS4 Pro hardware acceleration result has been verified for this build. Read the [Pro upgrade guide](PS4-PRO.md#checking-an-existing-installation) before changing an existing driver.

## Published v0.8.1 packages

The downloads and model table below describe the previous release. Use the included README for that version.

The launcher separates the requested stage, recorded startup and live WDDM status. It now checks DXGI and KMT adapter identity, reports WGL context failures, includes CPU OpenGL and a private Vulkan test loader, and matches game crashes to the launched process. See [Pro troubleshooting](PS4-PRO.md#checking-an-existing-installation) or [all models](ACCELERATION.md#checking-an-existing-installation). No kernel driver update is needed for a working v0.8.0 installation.

## Download v0.8.1 for Windows x64

Choose one complete driver ZIP. Each includes the launcher and a setup guide.

| Console | Download | Release notes and checksums |
| --- | --- | --- |
| PS4 Pro (CUH-7xxx) | [Pro-only ZIP, 33.1 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.1-pro.1/Liverpool-PS4-Pro-ONLY-v0.8.1-pro.1.zip) | [v0.8.1-pro.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.1-pro.1) |
| PS4 Fat, Slim or Pro | [All-model ZIP, 101.3 MB](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.1-test.1/Liverpool-v0.8.1-test.1.zip) | [v0.8.1-test.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.1-test.1) |

**Already running v0.8.0 drivers?** Close the previous launcher, extract the entire new ZIP to an empty folder and open **Panel\Liverpool.exe**. Leave the driver and stage unchanged. If you see **Requested 8**, open **Graphics tests > Run all tests** and then **Startup details** to check the live driver before making changes.

**Replacing an older ps4gpu driver?** Choose **Stage 0** in your current panel and restart before upgrading. See the [all-model guide](ACCELERATION.md), [Pro-only guide](PS4-PRO.md), [build instructions](native/SOURCES.md) and [driver audit](ENGINEERING.md).

Both kits include a CPU OpenGL test. The optional [standalone software OpenGL x64 ZIP](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.8.1-test.1/Liverpool-Software-OpenGL-x64-v0.8.1.zip) provides the same test separately. Extract it to its own folder and follow README.txt. GitHub's automatic source archives omit the compiled drivers.

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects your GPU, selects the matching driver, and saves a hardware report. With the WDDM driver, it also offers per-game profiles, performance charts, and a Direct3D 11 draw test.

> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.10.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.10.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.10.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.8 | 1080p display and optional SDMA test for desktop moves and fills |
| Pro CUH-7xxx (opt-in) | 1002:9924 | ps4gpu 1.1.0.4 | Experimental x64 D3D11 via DXVK and RADV, Vulkan and OpenGL |

The Pro display driver remains the default. The optional 3D package targets 64-bit Direct3D 11, Vulkan and OpenGL. There is no Pro hardware path here for 32-bit applications or Direct3D 12. The kit does not include AMD Software Adrenalin or firmware.

## Changes in v0.8.0-test.1

- Both WDDM builds initialize the frame-copy lock before use. Upgrade an older ps4gpu from Stage 0 after restarting. The Pro ps4dod 1.0.0.8 package is unchanged.
- The Pro OpenGL driver adds software recovery and a second presentation path. RADV now handles presentation failures per swapchain and avoids unused composition resources in hosted DXVK.
- Gaming has a two-level navigation bar, five profile tiles and a Custom settings view. Run **Graphics tests** and **Gaming > Games > Check game** before changing drivers. A **Clean launch** skips saved overrides. The optional separate x64 CPU OpenGL kit is intended for comparison.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Extract **Liverpool-v0.8.1-test.1.zip** or, for PS4 Pro only, **Liverpool-PS4-Pro-ONLY-v0.8.1-pro.1.zip** to a clean directory.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **System > Driver health > Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Pro, verify a stable desktop for two minutes and save a report before following the [optional Pro 3D test](ACCELERATION.md#optional-pro-3d-test) or [2D test](ACCELERATION.md#optional-pro-2d-test). On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

Development tests cover desktop OpenGL, Vulkan transfer, D3D11 and software rendering, model selection, SDMA locking and simulated startup failures. Console installation, HDMI behavior, actual game startup and performance remain unverified.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the original Fat and Slim Mesa, DXVK and vkd3d-proton components. The [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.8.1-test.1) includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
