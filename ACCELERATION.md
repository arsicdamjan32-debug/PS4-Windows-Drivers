# PS4 Windows graphics test kit v0.3.0-test.1

**Experimental. No physical PS4 was attached during development.** Keep your working display driver until you have a backup and a way to reach Safe Mode. A failed graphics start can hang Windows or leave HDMI blank. These community drivers do not include AMD Software Adrenalin. No performance improvement has been measured on a console.

| Console | PCI ID | Driver | What you can test |
|---|---|---|---|
| Fat CUH-10xx or 11xx | 1002:9920 | ps4gpu 1.0.5.0 | Stage 0 display and optional Stage 8 WDDM |
| Fat CUH-12xx | 1002:9922 | ps4gpu 1.0.5.0 | Same accelerated Liverpool engine with its own PCI ID |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.5.0 | Updated firmware checks, display, optional Stage 8 and telemetry |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.5 | 1080p display and optional one-start SDMA test for 2D desktop operations. No 3D acceleration |

## Install on a console

1. Start from a working 42EDK II desktop with an HDMI picture. Use x64 Windows build 19041 or newer with Test Mode already configured. The app leaves boot settings and console firmware alone. Back up Windows and prepare a recovery USB.
2. Extract the entire ZIP into a new folder. Keep Panel, ps4gpu and Gladius together. Open **Panel\Liverpool.exe** normally. Check the detected model and save a report before installation. Detection uses the live display PCI ID and PS4 ACPI markers. PS4F indicates the presence of a firmware table. Its headers, sizes, ranges and checksum are checked separately. No microcode is included in this kit.
3. If replacing Fat or Slim ps4gpu 1.0.3.0 or 1.0.4.0 or Slim 1.0.2.0 or 1.0.2.1, choose **Stage 0**, let the command finish and restart before updating. The previous Fat and Pro ps4dod 1.0.0.1 packages and Pro 1.0.0.2, 1.0.0.3 and 1.0.0.4 can be updated directly. Leave unrelated drivers alone.
4. Choose **Install driver** or **Update driver**. Confirm the model in the administrator prompt. The panel verifies package hashes and uses a local PS4 UEFI Test certificate. If needed it creates a nonexportable signing certificate and trusts it in Local Machine Root and Trusted Publishers. Trust persists after driver removal. The Liverpool installer also clears stale full-table requests and configures the shared Windows graphics router defaults. It does not install audio, network or storage drivers.
5. Restart when requested. Leave the desktop running for two minutes, reopen the panel and **Save report**. Verify the service and version in the table above. A successful install request alone does not confirm that the driver started. If it fails, check Device Manager and Windows\INF\setupapi.dev.log.

### Display updates on all models

Before mapping the screen, the driver checks that Windows has reserved its memory. A missing memory map or a conflict prevents startup. A full-screen update in the last 16 dirty rectangles supersedes earlier changes in the same frame. The display-only path combines consecutive changed rectangles when they form a single strip and skips redundant rectangles inside a pending update. A packed full-width strip takes one copy. Partial and padded updates preserve row padding. Active display recovery checks for a zero origin and matching EDK II memory controller settings.

**Refresh** reads the last startup record. **Save report** includes its UTC time, display mode, confirmation status and screen geometry. On Fat and Slim, compare the requested stage with the last recorded mode. A Stage 8 request can still result in a display-only start. Verify acceleration with **Draw test**. The record can be absent or stale and cannot authorize an installation or change stages.

### Pro

The Gladius panel shows the last firmware handoff and startup record. Wait two minutes with desktop activity, then select **Refresh**. The figures count display presents and bytes copied before the desktop confirmation check. They measure startup work only. A quiet desktop may take longer to confirm. The system CPU chart is live.

The Gladius driver keeps the running firmware display and uses a temporary read-only BAR5 mapping for the initial probe. If Windows grants ownership with empty display information, the fallback accepts only an active linear 1920 by 1080 GOP surface at the expected VRAM base. It cannot initialize an inactive HDMI link. A partial handoff, including a missing pitch, can be recovered when every supplied geometry and address field matches the verified active screen.

**Save report** includes the last probe's memory reservation, display pitch, interrupt type, firmware handoff, VRAM mapping and SDMA engine state. The initial probe is read-only. By default, the CPU handles desktop updates. The optional test below can use the GPU's SDMA0 copy engine for some large window moves and full-width solid fills. Other updates stay on the CPU. The driver still uses the Windows display-only interface. Pro has no accelerated 3D games, game profiles or 3D metrics in this build.

#### Optional Pro 2D test

1. First confirm a stable 1080p desktop on ps4dod 1.0.0.5 for at least two minutes and save a report. Check for Test Mode, a valid Gladius PS4F table with all eight firmware images, MSI interrupts and an active firmware display. If the test is unavailable, keep using the normal display path.
2. **A test can hang Windows or interrupt HDMI.** Save work, back up Windows and prepare Safe Mode recovery first. Select **Test 2D once**, approve the administrator prompt and confirm the warning. Select **Cancel 2D test** before restarting if you change your mind.
3. Restart once. The driver consumes the request before writing to the engine. It checks the current display, firmware, VRAM and engine state, then tests an offscreen fill and copy. A failed check or transfer should leave desktop updates on the CPU. A hardware hang can still require recovery.
4. Move a large window and leave the desktop active for two minutes. Choose **Refresh** and **Save report** before restarting again. Check the UTC time of the last SDMA record. **Desktop confirmed** refers to display startup. **SDMA self-test passed** means the offscreen test succeeded. Nonzero moves or fills show completed desktop operations. The record captures milestones such as the first successful operation and desktop confirmation. It may be stale and does not measure speed or ongoing activity.
5. After the request has been consumed, a normal restart returns to CPU updates. If the panel still shows a pending request, cancel it before restarting. For a blank screen or hang, follow the recovery steps below.

### Fat and Slim

The first installation uses **Stage 0**. The engine startup path verifies a 256, 512, 1024, 2048 or 4096 MiB reservation and checks the whole range against Windows memory before attempting a reset. Verify a stable picture before any acceleration test. Stage 8 requires the matching driver and a valid Liverpool PS4F layout with all eight microcode images. If the panel reports missing or invalid PS4F, stay at Stage 0 and check the boot environment. Do not copy firmware between models.

Save work, select **Stage 8**, check the command window for success, then restart twice. Leave the desktop running for at least 60 seconds after each boot. Run **Draw test**. Look for a successful Direct3D 11 shader readback using DXVK and RADV. A requested stage in the registry is insufficient proof of acceleration. Launch games through the panel to apply supported profiles. If the test fails, save a report. Choose **Stage 0** and restart once to return to display mode.

## Recovery

Use Windows Recovery, Troubleshoot, Advanced options, Startup Settings and Safe Mode. In Device Manager, open the display adapter and choose Driver, Roll Back Driver if available. Otherwise uninstall that device and remove its driver package. For manual recovery run **pnputil /enum-drivers** as administrator and match the published oemNN.inf against the saved report and original name. The original name is ps4dod.inf on Pro and ps4gpu.inf on Fat or Slim. Only after confirming the exact package use **pnputil /delete-driver oemNN.inf /uninstall** with the actual published name. Restart and confirm Basic Display or the previous working driver. Older ZIPs remain separate.

## Source and validation notes

Model and firmware references are in NarYuki/PS4-EDK2 revision 18f10837523d66cb1c9773de843ad5b57fb28ae4 under Ps4Pkg/Drivers/Ps4DisplayDxe/Dce8.c, Ps4Pkg/Include/Guid/Ps4GpuFw.h, phase4/gpu.c, payload/linux/ps4-kexec-common/firmware.h and windows/ps4gpu/umd/patches/0002. See also PS4-EDK2 pull request 33 and ps4boot/ps4-linux branch belize, drivers/gpu/drm/amd/amdgpu/gfx_v7_0.c for the different Gladius raster configuration. The kernel build inputs and instructions are in native/SOURCES.md. Required notices, third-party license terms and the PolyForm Noncommercial license are included. Standard INF verification reports two legacy shared router registry warnings for ps4gpu. The Pro INF passes the Windows driver isolation check. No Microsoft production signing or console certification is claimed.
