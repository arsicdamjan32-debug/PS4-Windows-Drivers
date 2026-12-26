# PS4 Windows Drivers

**[PS4 Pro ONLY | Download v0.4.0-pro.1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.4.0-pro.1/Liverpool-PS4-Pro-ONLY-v0.4.0-pro.1.zip)** for CUH-7xxx (1002:9924). [Pro setup and recovery](PS4-PRO.md). This edition excludes Fat and Slim. The Pro drivers are unchanged from v0.4.0-test.1.

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects your GPU, selects the matching driver, and saves a hardware report. With the WDDM driver, it also offers per-game profiles, performance charts, and a Direct3D 11 draw test.

**[Download the multi-model test kit](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.4.0-test.1/Liverpool-v0.4.0-test.1.zip)** · [Setup and recovery](ACCELERATION.md) · [Release notes](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.4.0-test.1) · [Build from source](native/SOURCES.md)

> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.6.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.6.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.6.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.5 | 1080p display and optional SDMA test for desktop moves and fills |
| Pro CUH-7xxx (opt-in) | 1002:9924 | ps4gpu 1.1.0.0 | Experimental x64 D3D11 via DXVK and RADV, and Vulkan |

The Pro display driver remains the default. The optional 3D package targets 64-bit Direct3D 11 and Vulkan. There is no Pro hardware path here for 32-bit applications, Direct3D 12 or OpenGL. The kit does not include AMD Software Adrenalin or firmware.

## Changes in v0.4.0-test.1

- **Pro** gets a separate Gladius WDDM driver and a [patched x64 Mesa RADV renderer](native/gladius-radv.patch). The panel offers **Install 3D test** from a working ps4dod 1.0.0.5 installation. A valid Gladius PS4F table is required. Cancel any queued 2D test first.
- **Fat and Slim** check firmware and MSI interrupts before a GPU reset and can recover missing pitch on a verified active display. Select **Stage 0** and restart before updating from ps4gpu 1.0.3.0, 1.0.4.0 or 1.0.5.0.
- **All WDDM drivers** report the last engine startup step. Use the panel to check for failure or fallback before continuing to the next restart.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Download **Liverpool-v0.4.0-test.1.zip** from the prerelease. GitHub's automatic source archives omit the compiled drivers. Extract the whole test kit to a clean folder.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Pro, verify a stable desktop for two minutes and save a report before following the [optional Pro 3D test](ACCELERATION.md#optional-pro-3d-test) or [2D test](ACCELERATION.md#optional-pro-2d-test). On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

The Windows development PC passed 170 panel checks, 16,384 rectangle cases, 32,768 batches and 65,536 memory range cases. Simulated Pro tests covered 128 overlapping moves, fills, failed readback and timeouts. The Direct3D test used the PC's GPU. Console installation, game performance, and stability still need hardware testing.

[Open an issue](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/new) with the CUH model, Windows build, 42EDK II version, driver version, requested stage, and what happened. Review the panel report for personal information before sharing. Keep firmware, certificates, keys, and console serial numbers private.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the original Fat and Slim Mesa, DXVK and vkd3d-proton components. The release includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
