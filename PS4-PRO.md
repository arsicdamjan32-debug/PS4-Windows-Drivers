# Liverpool v0.7.0-pro.1 | PS4 Pro only

**Only for PS4 Pro CUH-7xxx with Gladius GPU 1002:9924 running Windows on 42EDK II.** Fat and Slim owners should use the multi-model edition. This ZIP contains the same Pro drivers as Liverpool v0.7.0-test.1.

> [!WARNING]
> Experimental. Pro 3D has not been verified on a physical console. A driver failure can freeze Windows or leave HDMI blank. Back up Windows and prepare a recovery USB with Safe Mode access before installing. The package includes no AMD Adrenalin or firmware.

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

## Installation

1. Start with working HDMI on 42EDK II, x64 Windows build 19041 or later and Test Mode already enabled. Extract **Liverpool-PS4-Pro-ONLY-v0.7.0-pro.1.zip** into a clean folder. Keep Panel, Gladius and ps4gpu together. The ps4gpu directory contains the stage controls and notices.
2. Run **Panel\Liverpool.exe** normally. Confirm PS4 Pro and PCI ID 1002:9924. Choose **Save report** and keep the report for recovery. Stop if the hardware does not match.
3. For an existing ps4gpu 1.1.0.0 through 1.1.0.2 installation, choose **Stage 0** and restart before using **Update driver**. Verify a stable Stage 0 desktop on ps4gpu 1.1.0.3 and proceed to step 3 of the optional test. For an older ps4dod driver cancel any pending 2D test first. If you need the Pro display driver, choose **Install driver** or **Update driver**. The installer requests administrator approval and may create a trusted local signing certificate. Trust can persist after driver removal. Restart and check for a stable 1080p desktop on ps4dod 1.0.0.8 for two minutes. Save another report. You can stay here for display only.

## Optional Pro 3D test

The experimental driver targets 64-bit Direct3D 11 via DXVK and RADV, Vulkan and OpenGL. It defaults to CPU desktop composition. There is no 32-bit or Direct3D 12 acceleration in this kit. A working desktop alone cannot confirm 3D acceleration.

1. Cancel any pending 2D test. Check that the panel reports valid Gladius PS4F headers for all eight images. If **Install 3D test** is unavailable, check the panel message and keep your working driver.
2. **Install 3D test** replaces the active display driver. After installation, restart and confirm a stable **Stage 0** desktop on ps4gpu 1.1.0.3 for two minutes. Save a report before proceeding.
3. Save work, choose **Stage 8** and check the command succeeded. Restart once, wait at least one minute, then **Refresh** and **Save report**. On the first restart, display-only mode is expected. Check for a stable desktop, current desktop confirmation and **Stage 8 queued** before the second restart. The paging test runs during the second start. If startup fails or the display is unstable, stop, choose **Stage 0** and restart. Use recovery if needed.
4. After a successful first start, restart again and wait another minute. Confirm full WDDM startup passed and select **Draw test**. Look for successful 720p shader readback via DXVK and RADV. Choose **Save report** after the test. Remove personal information before sharing reports.

## Recovery

To disable acceleration, choose **Stage 0** and restart once. This keeps ps4gpu in display mode. To restore the previous driver, boot into Windows Recovery, then Troubleshoot, Advanced options, Startup Settings and Safe Mode. In Device Manager open the display adapter, select Driver and use Roll Back Driver if available. Otherwise uninstall the affected display device and remove only its matching driver package. Check the saved report and driver version first. The original file is ps4gpu.inf for the Pro 3D test and ps4dod.inf for Pro display. Restart and verify Basic Display or the previous working driver.

## Source and notices

See the matching multi-model kit for the panel, kernel and renderer build sources. Pro RADV uses the revision and patches in native/SOURCES.md. The original component list in ps4gpu/licenses describes the upstream distribution. This kit omits the Fat and Slim drivers and vkd3d-proton. Required notices and license terms accompany the drivers in ps4gpu. This is an unofficial noncommercial community build.
