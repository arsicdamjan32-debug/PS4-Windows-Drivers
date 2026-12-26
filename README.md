# PS4 Windows Drivers

**Development build v0.2.0-test.2** adds framebuffer memory checks, a full-screen copy shortcut, driver startup records and a Pro diagnostics view. The download below remains Test 1. Follow [the build instructions](native/SOURCES.md) for this branch.

Liverpool is an experimental Windows graphics driver and control panel for PlayStation 4 consoles running [42EDK II](https://github.com/NarYuki/PS4-EDK2). The panel detects your GPU, selects the matching driver, and saves a hardware report. On Fat and Slim, it also offers per-game profiles, performance charts, and a Direct3D 11 draw test.

**[Download the test kit](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/download/v0.2.0-test.1/Liverpool-Acceleration-Test.zip)** · [Setup and recovery](ACCELERATION.md) · [Release notes](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.2.0-test.1) · [Build from source](native/SOURCES.md)

> [!WARNING]
> No physical PS4 has been tested with this build. A display driver failure can leave Windows without video. Back up your system first and make sure you can reach Safe Mode.

## Model support

| Console | PCI device | Driver | Graphics support |
| --- | --- | --- | --- |
| Fat (Phat) CUH-10xx and 11xx | 1002:9920 | ps4gpu 1.0.5.0 | Display and experimental WDDM acceleration |
| Fat (Phat) CUH-12xx | 1002:9922 | ps4gpu 1.0.5.0 | Display and experimental WDDM acceleration |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.5.0 | Display and experimental WDDM acceleration |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.4 | 1080p display only, active framebuffer recovery and diagnostics |

**PS4 Pro has no 3D acceleration in this release.** Its Gladius GPU needs a separate rendering implementation. AMD Software Adrenalin and console firmware are outside this package.

## Changes in v0.2.0-test.2

- All models combine adjacent display updates and check the active screen origin before recovering a missing display.
- Pro can recover a missing pitch from a matching 1080p scanout. Save a report to check the VRAM mapping and read-only SDMA engine state at startup.
- Fat and Slim verify the complete VRAM reservation before attempting an engine reset. Select **Stage 0** and restart before upgrading from ps4gpu 1.0.3.0 or 1.0.4.0. Pro can update directly from ps4dod 1.0.0.2 or 1.0.0.3.

## Getting started

1. Start with a working 42EDK II installation of Windows x64 build 19041 or newer. The driver requires Test Mode. Read the [installation and recovery guide](ACCELERATION.md) before making changes.
2. Download **Liverpool-Acceleration-Test.zip** from the prerelease. GitHub's automatic source archives omit the compiled drivers. Extract the whole test kit to a clean folder.
3. Open **Panel\Liverpool.exe**. Confirm your model and choose **Save report** before installing. The panel requests administrator approval before installation. It uses a local test certificate, which can remain trusted after removal.
4. Start in display mode. On Fat or Slim, verify a stable desktop and valid firmware before trying **Stage 8**. Follow the restart instructions in the guide and run **Draw test** to check the rendering path.

## Testing and feedback

The Windows development PC passed 133 panel checks, 16,384 framebuffer copy cases and 32,768 batches of rectangles. The Direct3D test used the PC's GPU. Console installation, game performance, and stability still need hardware testing.

[Open an issue](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/new) with the CUH model, Windows build, 42EDK II version, driver version, requested stage, and what happened. Review the panel report for personal information before sharing. Keep firmware, certificates, keys, and console serial numbers private.

## Source and credits

- [Panel and installer](src) contain the Windows application, hardware detection, and Direct3D test.
- [Kernel changes and tests](native) contain build scripts and patches on top of [NarYuki's PS4-EDK2](https://github.com/NarYuki/PS4-EDK2) and [D-Ogi's amdgpu-wddm](https://github.com/D-Ogi/amdgpu-wddm).
- [Graphics library revisions](ps4gpu/licenses/SOURCES.txt) identify the upstream Mesa, DXVK and vkd3d-proton components. The release includes the corresponding vkd3d-proton source archive.

The modified driver follows the [PolyForm Noncommercial 1.0.0 license](ps4gpu/LICENSE.md). See the [required notices](ps4gpu/NOTICE), [third-party credits](THIRD-PARTY.md) and [component licenses](ps4gpu/licenses). This is an unofficial community build.
