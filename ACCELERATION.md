# PS4 Windows graphics test kit v0.7.0-test.1

**Experimental. No physical PS4 was attached during development.** Keep your working display driver until you have a backup and a way to reach Safe Mode. A failed graphics start can hang Windows or leave HDMI blank. These community drivers do not include AMD Software Adrenalin. No performance improvement has been measured on a console.

| Console | PCI ID | Driver | What you can test |
|---|---|---|---|
| Fat CUH-10xx or 11xx | 1002:9920 | ps4gpu 1.0.9.0 | Stage 0 display and optional Stage 8 WDDM |
| Fat CUH-12xx | 1002:9922 | ps4gpu 1.0.9.0 | Same accelerated Liverpool engine with its own PCI ID |
| Slim CUH-2xxx | 1002:9923 | ps4gpu 1.0.9.0 | Updated firmware checks, display, optional Stage 8 and telemetry |
| Pro CUH-7xxx | 1002:9924 | ps4dod 1.0.0.8 | 1080p display and optional one-start SDMA test for 2D desktop operations |
| Pro CUH-7xxx (opt-in) | 1002:9924 | ps4gpu 1.1.0.3 | Experimental x64 Direct3D 11 via DXVK and RADV, Vulkan and OpenGL |

## Changes in v0.7.0-test.1

- The Pro test driver includes a paired x64 Mesa OpenGL ICD and RadeonSI window bridge. CPU desktop composition remains the default on Pro.
- Aligned display-only copies can use 64-bit writes on write-combined framebuffers. WDDM channel conversion writes complete aligned pixels.
- The panel checks display timing, tests OpenGL in a child process and reports game startup failures.

## If a game closes immediately or the desktop feels slow

1. Start the panel and use **Gaming > Add game** to select the game executable, such as GeometryDash.exe. Keep it selected. You can run the game from Steam. **System > Save report** includes the selected executable name, its architecture and a matching Application Error 1000 event if available. The search covers up to 32 recent errors within one day. Review the report before sharing it.
2. Run **System > OpenGL test**. The separate x64 process creates a small window, checks the OpenGL version, reads back two colors and requests two swaps. Record the renderer, version and **PS4 ICD loaded** result. GDI Generic, OpenGL 1.1 or a failed context cannot demonstrate the PS4 OpenGL path. A pass checks rendering and swap calls only. Confirm the game actually displays frames on HDMI.
3. Pro acceleration requires the optional ps4gpu package with successful full Stage 8 startup. The default ps4dod driver and Stage 0 provide desktop display. Pro has no 32-bit OpenGL driver. Keep Steam open if the game requires it. A launch through the panel also records the direct child exit code and elapsed time. An early zero exit can be a launcher handoff. Check the Steam launch separately. Avoid copying random DLLs into the game folder.
4. While dragging a window, check **System** for the desktop compositor's displayed frames per second and dropped frames, when available. The count can fall at idle. **Refresh** rechecks the Windows mode. A legacy frequency of 0 or 1 means default. The panel checks the active target and path before showing **Refresh unspecified**. Check the monitor's own signal information for the HDMI timing. The driver keeps the firmware mode. This update does not force 60 Hz or change Windows Settings.
5. Save a report after the tests. Include the exact game build, whether Steam was used and any crash time. Leave the driver at Stage 0 if startup or rendering is unstable. See the recovery steps below.

## Dashboard and launcher

- **Home** shows the detected GPU, version, Windows primary display mode and startup status. Select **System > Save report** for a ZIP with driver status, startup data, selected overrides, 60 recent samples and an accessible Windows bugcheck summary. The report excludes full crash dumps. A text report is also available.
- **Gaming** scans a folder you select and lets you choose the executables to add. Manual add, artwork, launch arguments, priority and an option to leave logical CPU 0 free are per game. Playtime follows the direct child process while the panel is open. Close or remove launchers that spawn a different executable from your measurement plan.
- Set a **Global profile** on Home. Power Saver targets 30 FPS, Balanced targets 60, Performance requests uncapped rendering and Competitive requests an uncapped one-frame queue. Custom exposes the six renderer defaults in Display. Individual game values override them. These presets pass process-local renderer hints. They do not change power rails. Some games ignore hints. Reset launch settings clears overrides and arguments. An interrupted launch or negative exit code triggers the same reset and retains profiles.json.before-reset under %LOCALAPPDATA%\Liverpool. The installed driver stays in place.
- **Performance** samples once per second. Missing values appear as dashes. Ctrl+Shift+O toggles a separate always-on-top HUD for windowed or borderless games. Click Metrics to expand the controls. Ctrl+Shift+L starts and stops CSV under %LOCALAPPDATA%\Liverpool\Metrics. Optional DXGI capture uses ETW event 42 from the launched process only. Windows may deny tracing. Avoid running games elevated to work around tracing permissions. DXGI present cadence may include multiple swap chains and differs from scanout. 1% and 0.1% lows use the mean slowest intervals of the last 2048 presents. CSV includes QPC ticks and frequency. Blank frame_ms marks a hardware sample, -1 means unavailable. Hardware values on frame rows are sampled at batch collection. No overlay injection or service is installed.
- **Display** shows the primary desktop mode. Check size before clearing the shared Windows-user Mesa shader cache. Close other games first. Cache clearing is limited to recognized Mesa blob names and can cause recompilation. Scaling, sharpening, enhanced sync, color controls, custom modes and direct fan, clock and power changes remain disabled. **Cooling** displays the reference curve and sensor reading when available. Use 42EDK II Setup for fan settings.
- **Panel\Compact.exe** is a standalone native x64 alternative without .NET, PDH or WMI. It reads the primary display's v1 telemetry and can launch one executable with a process-local preset when the driver reports full WDDM in D0. It cannot install a driver. The full panel uses WinForms, .NET Framework 4.8 including System.Web.Extensions, DXGI, D3D11, D3DCompiler, PDH and the bundled native DLL. The installer also needs Windows PowerShell and signing components. Stripped images may omit these.

## Install on a console

1. Start from a working 42EDK II desktop with an HDMI picture. Use x64 Windows build 19041 or newer with Test Mode already configured. The app leaves boot settings and console firmware alone. Back up Windows and prepare a recovery USB.
2. Extract the entire ZIP into a new folder. Keep Panel, ps4gpu and Gladius together. Open **Panel\Liverpool.exe** normally. Check the detected model and save a report before installation. Detection uses the live display PCI ID and PS4 ACPI markers. PS4F indicates the presence of a firmware table. Its headers, sizes, ranges and checksum are checked separately. No microcode is included in this kit.
3. For previous ps4gpu versions, select **Stage 0** and restart before upgrading. This covers Fat and Slim 1.0.3.0 through 1.0.8.0, Slim 1.0.2.0 or 1.0.2.1, and Pro 1.1.0.0 through 1.1.0.2. Confirm a stable desktop. Pro WDDM updates directly to ps4gpu 1.1.0.3. Pro ps4dod 1.0.0.1 through 1.0.0.7 updates to the new display driver first. Cancel any pending 2D test before updating. The previous Fat ps4dod 1.0.0.1 package can be updated directly. Leave unrelated drivers alone.
4. Choose **Install driver** or **Update driver**. Confirm the model in the administrator prompt. The panel verifies package hashes and uses a local PS4 UEFI Test certificate. If needed it creates a nonexportable signing certificate and trusts it in Local Machine Root and Trusted Publishers. Trust persists after driver removal. The Liverpool installer also clears stale full-table requests and configures the shared Windows graphics router defaults. It does not install audio, network or storage drivers.
5. Restart when requested. Leave the desktop running for two minutes, reopen the panel and **Save report**. Verify the service and version in the table above. A successful install request alone does not confirm that the driver started. If it fails, check Device Manager and Windows\INF\setupapi.dev.log.

### Display updates on all models

Before mapping the screen, the driver checks that Windows has reserved its memory. A missing memory map or a conflict prevents startup. A full-screen update in the last 16 dirty rectangles supersedes earlier changes in the same frame. The display-only path combines changed rectangles when they form a single strip and skips redundant rectangles inside a pending update. A packed full-width strip takes one copy. Partial and padded updates preserve row padding. Active display recovery checks for a zero origin and matching EDK II memory controller settings.

**Refresh** reads the last startup record. **Save report** includes its UTC time, display mode, confirmation status and screen geometry. On any ps4gpu driver, compare the requested stage with the last recorded mode. A Stage 8 request can still result in a display-only start. Verify acceleration with **Draw test**. The record can be absent or stale and cannot authorize an installation or change stages.

## Optional Pro 3D test

**This replaces the active Pro display driver and can leave Windows without video.** Back up your system and prepare a recovery USB before switching. The experimental four-shader-engine configuration remains unverified on a physical Pro. The desktop compositor defaults to CPU rendering. The Pro test targets 64-bit Direct3D 11, Vulkan and OpenGL applications. It does not include 32-bit or Direct3D 12 hardware support.

1. If already using ps4gpu 1.1.0.3, confirm a stable Stage 0 desktop and proceed to step 3. Otherwise check that the panel detects Pro (1002:9924) with ps4dod 1.0.0.8 running normally. If necessary use the display installation steps above first. Confirm a stable desktop for two minutes and **Save report**. Cancel any pending 2D test. Check for valid Gladius PS4F firmware with all eight images. If **Install 3D test** is unavailable, keep the display driver and check the panel message.
2. Choose **Install 3D test**, confirm the model, wait for installation to finish and restart. At **Stage 0**, verify a stable desktop for two minutes and confirm ps4gpu 1.1.0.3. Save a report. Stop here if the display or driver is unhealthy.
3. Save work, choose **Stage 8** and check that the command succeeds. Restart once and allow at least a minute for the desktop to settle. Select **Refresh** and **Save report**. On the first restart, display-only mode is expected. Look for a current **Stage 8 queued** message and desktop confirmation. Wait for both before restarting again. If the message is missing, save a report and stop. The paging test runs during the second start. If startup fails or the display is unstable, stop, choose **Stage 0** and restart. Use recovery if needed.
4. After a successful first start, restart a second time and wait another minute. Confirm the startup record shows WDDM stage 8 and full WDDM startup passed. Run **Draw test**. Look for Direct3D 11 via DXVK and RADV with a successful 720p shader readback. Choose **Save report** after the test. A working desktop or a Stage 8 request alone does not verify 3D acceleration. Review reports for private information before sharing.
5. To disable the engine test, choose **Stage 0** and restart once. This keeps ps4gpu installed in display mode. To restore ps4dod, use the recovery steps below.

## Pro display and 2D test (ps4dod)

The Gladius panel shows the last firmware handoff and startup record. Wait two minutes with desktop activity, then select **Refresh**. The figures count display presents and bytes copied before the desktop confirmation check. They measure startup work only. A quiet desktop may take longer to confirm. The system CPU chart is live.

The Gladius driver keeps the running firmware display and uses a temporary read-only BAR5 mapping for the initial probe. If Windows grants ownership with empty display information, the fallback accepts only an active linear 1920 by 1080 GOP surface at the expected VRAM base. It cannot initialize an inactive HDMI link. A partial handoff, including a missing pitch, can be recovered when every supplied geometry and address field matches the verified active screen.

**Save report** includes the last probe's memory reservation, display pitch, interrupt type, firmware handoff, VRAM mapping and SDMA engine state. The initial probe is read-only. By default, the CPU handles desktop updates. The optional test below can use the GPU's SDMA0 copy engine for some large window moves and full-width solid fills. Other updates stay on the CPU. The driver still uses the Windows display-only interface. The ps4dod driver provides no 3D rendering, game profiles or 3D metrics.

#### Optional Pro 2D test

1. First confirm a stable 1080p desktop on ps4dod 1.0.0.8 for at least two minutes and save a report. Check for Test Mode, a valid Gladius PS4F table with all eight firmware images, MSI interrupts and an active firmware display. If the test is unavailable, keep using the normal display path.
2. **A test can hang Windows or interrupt HDMI.** Save work, back up Windows and prepare Safe Mode recovery first. Select **Test 2D once**, approve the administrator prompt and confirm the warning. Select **Cancel 2D test** before restarting if you change your mind.
3. Restart once. The driver consumes the request before writing to the engine. It checks the current display, firmware, VRAM and engine state, then tests an offscreen fill and copy. A failed check or transfer should leave desktop updates on the CPU. A hardware hang can still require recovery.
4. Move a large window and leave the desktop active for two minutes. Choose **Refresh** and **Save report** before restarting again. Check the UTC time of the last SDMA record. **Desktop confirmed** refers to display startup. **SDMA self-test passed** means the offscreen test succeeded. Nonzero moves or fills show completed desktop operations. The record captures milestones such as the first successful operation and desktop confirmation. It may be stale and does not measure speed or ongoing activity.
5. After the request has been consumed, a normal restart returns to CPU updates. If the panel still shows a pending request, cancel it before restarting. For a blank screen or hang, follow the recovery steps below.

## Fat and Slim

The first installation uses **Stage 0**. The engine startup path verifies a 256, 512, 1024, 2048 or 4096 MiB reservation and checks the whole range against Windows memory before attempting a reset. For stages 4 and above, the new driver checks PS4F and MSI interrupts before resetting the GPU. If firmware omits the pitch, recovery requires a verified active screen matching the supplied fields. Check the last engine step in the report. Verify a stable picture before any acceleration test. Stage 8 requires the matching driver and a valid Liverpool PS4F layout with all eight microcode images. If the panel reports missing or invalid PS4F, stay at Stage 0 and check the boot environment. Do not copy firmware between models.

Save work, select **Stage 8**, check the command window for success, then restart. Wait for a stable display-only desktop for at least a minute. Select **Refresh** and check for a current **Stage 8 queued** message and desktop confirmation before the second restart. Wait another minute after that restart and confirm full WDDM startup passed. Stop on any failure or missing confirmation and return to Stage 0. Run **Draw test**. Look for a successful Direct3D 11 shader readback using DXVK and RADV. A requested stage in the registry is insufficient proof of acceleration. Launch games through the panel to apply supported profiles. If the test fails, save a report. Choose **Stage 0** and restart once to return to display mode.

## Recovery

Use Windows Recovery, Troubleshoot, Advanced options, Startup Settings and Safe Mode. In Device Manager, open the display adapter and choose Driver, Roll Back Driver if available. Otherwise uninstall that device and remove its driver package. For manual recovery run **pnputil /enum-drivers** as administrator and match the published oemNN.inf against the saved report and original name. The original name is ps4dod.inf for Pro display only, or ps4gpu.inf for Pro 3D, Fat or Slim. Verify the version and device ID. Only after confirming the exact package use **pnputil /delete-driver oemNN.inf /uninstall** with the actual published name. Restart and confirm Basic Display or the previous working driver. Older ZIPs remain separate.

## Source and validation notes

See [engineering review, telemetry ABI and hardware checklist](ENGINEERING.md).

Model and firmware references are in NarYuki/PS4-EDK2 revision 18f10837523d66cb1c9773de843ad5b57fb28ae4 under Ps4Pkg/Drivers/Ps4DisplayDxe/Dce8.c, Ps4Pkg/Include/Guid/Ps4GpuFw.h, phase4/gpu.c, payload/linux/ps4-kexec-common/firmware.h and windows/ps4gpu/umd/patches/0002. See also PS4-EDK2 pull request 33 and ps4boot/ps4-linux branch belize, drivers/gpu/drm/amd/amdgpu/gfx_v7_0.c for the different Gladius raster configuration. The kernel build inputs and instructions are in native/SOURCES.md. Required notices, third-party license terms and the PolyForm Noncommercial license are included. Standard INF verification reports two legacy shared router registry warnings for ps4gpu. The Pro display-only INF passes the Windows driver isolation check. No Microsoft production signing or console certification is claimed.
