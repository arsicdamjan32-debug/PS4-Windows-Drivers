# PS4 Windows Drivers

**Liverpool v0.7.0-test.1 for PS4 Fat, Slim and Pro**

Development build. See the [all-model guide](ACCELERATION.md), [Pro-only guide](PS4-PRO.md), [build instructions](native/SOURCES.md) and [driver audit](ENGINEERING.md). The [v0.6 prereleases](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases) predate the Pro OpenGL driver. GitHub source archives omit the compiled drivers.

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects your GPU, selects the matching driver, and saves a hardware report. With the WDDM driver, it also offers per-game profiles, performance charts, and a Direct3D 11 draw test.

> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.9.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.9.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.9.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.8 | 1080p display and optional SDMA test for desktop moves and fills |
| Pro CUH-7xxx (opt-in) | 1002:9924 | ps4gpu 1.1.0.3 | Experimental x64 D3D11 via DXVK and RADV, Vulkan and OpenGL |

The Pro display driver remains the default. The optional 3D package targets 64-bit Direct3D 11, Vulkan and OpenGL. There is no Pro hardware path here for 32-bit applications or Direct3D 12. The kit does not include AMD Software Adrenalin or firmware.

## Changes in v0.7.0-test.1

- Pro WDDM now includes experimental x64 OpenGL. Try **System > OpenGL test** before launching the game. The panel can record early exits and recent Windows application errors for the selected game.
- Windows target refresh and DWM activity are reported separately. The display-only driver still inherits the firmware timing. The desktop copy path uses wider writes for aligned surfaces.
- Before upgrading an installed ps4gpu driver, choose **Stage 0** and restart. Pro display users should cancel any pending 2D test before updating ps4dod.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Extract **Liverpool-v0.7.0-test.1.zip** or, for PS4 Pro only, **Liverpool-PS4-Pro-ONLY-v0.7.0-pro.1.zip** to a clean directory.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **System > Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Pro, verify a stable desktop for two minutes and save a report before following the [optional Pro 3D test](ACCELERATION.md#optional-pro-3d-test) or [2D test](ACCELERATION.md#optional-pro-2d-test). On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

The Windows development PC passed 265 all-model and 147 Pro-only panel checks, 16,384 rectangle cases, 32,768 batches and 65,536 memory range cases. Simulated Pro tests covered 128 overlapping moves, fills, failed readback and timeouts. The Direct3D and OpenGL tests used the PC's GPU. Console installation, game performance, and stability still need hardware testing.

[Open an issue](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/new) with the CUH model, Windows build, 42EDK II version, driver version, requested stage, and what happened. Review the panel report for personal information before sharing. Keep firmware, certificates, keys, and console serial numbers private.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the original Fat and Slim Mesa, DXVK and vkd3d-proton components. The [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.6.0-test.1) includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
