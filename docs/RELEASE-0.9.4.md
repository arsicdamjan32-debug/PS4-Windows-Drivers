# Liverpool v0.9.4-test.1

December 29, 2026 | PS4 Fat, Slim and Pro | Windows x64 test release

Download **Liverpool-Setup-v0.9.4-x64.zip**, extract it and run the EXE. The separate EXE is identical. Source is available under this release tag. SHA256SUMS.txt covers the installer, ZIP and corresponding vkd3d-proton source archive.

## Updated drivers

| Model | PCI ID | Driver |
|---|---|---|
| Fat and Slim | 1002:9920, 9922, 9923 | ps4gpu 1.0.15.0 |
| Pro display-only | 1002:9924 | ps4dod 1.0.0.13 |
| Pro WDDM | 1002:9924 | ps4gpu 1.1.0.10 |

## Changes

- Guard scanout copies and flips against hidden sources and non-D0 power states. Recheck state after waiting for the scanout lock. Serialize legacy blanking with pending copies and synchronized flips.
- Validate the entire GPU indirect-buffer address range before submission.
- Preserve recovery for previous packages and accept the new driver versions in the bounded Stage 0 recovery checks.
- Add x64 and x86 D3D9 HAL draw, readback and presentation tests. Match a game's imported D3D9 API to the appropriate preflight test.
- Keep strict D3D12 pixel checks and report expected and actual colors, mismatch counts, affected rows, pitch, fences and device-removal status.
- Include a read-only startup collector for Safe Mode diagnosis when the Pro panel cannot open.
- Rebuild and validate native panel helpers during installer creation. Reject stale helpers without the current exports or x86 dispatch.

The miniports and panel helpers were rebuilt from current source. Mesa, DXVK, vkd3d-proton and private renderer/runtime binaries retain their pinned v0.9.0 bytes. No new IOCTL, fan write, firmware command or forced CPU clock is introduced.

## Verification

- All three x64 miniports built. InfVerif and Inf2Cat passed with four existing warning 1304 reports for legacy AddReg entries.
- Kernel lifecycle, visibility, DMA, submission, recovery and source-patch regression checks passed with simulated inputs.
- 227 all-model and 149 Pro-only stage-plan cases passed. All four model first-install request fixtures passed.
- The packaged panel passed 1,012 self-tests. Compact self-test and 22 activation checks passed.
- Private installer tests verified 98 of 98 files, shortcuts, repair, Compact selection, deliberate mismatch refusal, restore and clean uninstall. Public and private payload manifests matched. The public installer archive and ZIP passed integrity checks.
- x86 and x64 D3D9 host draws and pinned graphics-engine interface checks passed on the development PC.

See the [verification record](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/blob/v0.9.4-test.1/docs/VALIDATION-0.9.4.md) for exact scope, changed files and hardware acceptance work.

## Known limitations and recovery

**No physical PS4 was available for this validation.** [Pro black-screen freezing, issue 1](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/1), [Slim game crashes and D3D12 corruption, issue 2](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/issues/2) remain open. This release fixes identified software defects and adds targeted diagnostics. It does not establish a cure for those console reports or universal game compatibility. No measured FPS improvement is claimed.

The installer is unsigned. Driver installation uses the documented test-signing process. Stage 0 remains the installation default and Stage 8 remains a guarded opt-in. Keep a recovery USB and Safe Mode route ready. Save the report before changing a working driver. Follow [INSTALL.md](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/blob/v0.9.4-test.1/INSTALL.md) and the [Pro recovery guide](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/blob/v0.9.4-test.1/PS4-PRO.md). For a freeze before the panel opens, run the included native/collect-startup.ps1 from Safe Mode before removing the failed package. Review reports before sharing them.
