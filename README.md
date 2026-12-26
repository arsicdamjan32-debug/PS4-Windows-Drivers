# PS4 Windows Drivers

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects your GPU, selects the matching driver, and saves a hardware report. On Fat and Slim, it also offers per-game profiles, performance charts, and a Direct3D 11 draw test.

**[Download the test kit](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.3.0-test.1/Liverpool-v0.3.0-test.1.zip)** · [Setup and recovery](ACCELERATION.md) · [Release notes](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.3.0-test.1) · [Build from source](native/SOURCES.md)

> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.5.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.5.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.5.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.5 | 1080p display and optional SDMA test for desktop moves and fills |

**PS4 Pro has no 3D acceleration in this release.** Its Gladius GPU needs a separate rendering implementation. AMD Software Adrenalin and console firmware are outside this package.

## Changes in v0.3.0-test.1

- Pro users can select **Test 2D once** for the next driver start. The default path uses the CPU. After an offscreen SDMA0 self-test, eligible large window moves and solid fills can use the GPU copy engine. **Save report** shows the test result and a snapshot of completed operations.
- All models check framebuffer memory before mapping it, skip redundant screen updates and report the last driver startup. The Pro panel also shows display handoff and engine diagnostics.
- Fat and Slim users upgrading from ps4gpu 1.0.3.0 or 1.0.4.0 should select **Stage 0** and restart before updating. Pro users can update directly from ps4dod 1.0.0.2, 1.0.0.3 or 1.0.0.4.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Download **Liverpool-v0.3.0-test.1.zip** from the prerelease. GitHub's automatic source archives omit the compiled drivers. Extract the whole test kit to a clean folder.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Pro, verify a stable desktop for two minutes and save a report before following the [optional 2D test instructions](ACCELERATION.md#optional-pro-2d-test). On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

The Windows development PC passed 155 panel checks, 16,384 rectangle cases, 32,768 batches and 65,536 memory range cases. Simulated Pro tests covered 128 overlapping moves, fills, failed readback and timeouts. The Direct3D test used the PC's GPU. Console installation, game performance, and stability still need hardware testing.

[Open an issue](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/new) with the CUH model, Windows build, 42EDK II version, driver version, requested stage, and what happened. Review the panel report for personal information before sharing. Keep firmware, certificates, keys, and console serial numbers private.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the upstream Mesa, DXVK and vkd3d-proton components. The release includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
