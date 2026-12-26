# Liverpool v0.4.0-pro.1 | PS4 Pro only

**Only for PS4 Pro CUH-7xxx with Gladius GPU 1002:9924 running Windows on 42EDK II.** PS4 Fat and Slim owners should use the [multi-model release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.4.0-test.1). This ZIP contains only Pro display and 3D drivers. The Pro drivers are unchanged from v0.4.0-test.1. If you already installed them, you can use this panel without reinstalling.

> [!WARNING]
> Experimental. Pro 3D has not been verified on a physical console. A driver failure can freeze Windows or leave HDMI blank. Back up Windows and prepare a recovery USB with Safe Mode access before installing. The package includes no AMD Adrenalin or firmware.

## Installation

1. Start with working HDMI on 42EDK II, x64 Windows build 19041 or later and Test Mode already enabled. Extract **Liverpool-PS4-Pro-ONLY-v0.4.0-pro.1.zip** into a clean folder. Keep Panel, Gladius and ps4gpu together. The ps4gpu directory contains the stage controls and notices.
2. Run **Panel\Liverpool.exe** normally. Confirm PS4 Pro and PCI ID 1002:9924. Choose **Save report** and keep the report for recovery. Stop if the hardware does not match.
3. If you need the Pro display driver, choose **Install driver** or **Update driver**. The installer requests administrator approval and may create a trusted local signing certificate. Trust can persist after driver removal. Restart and check for a stable 1080p desktop on ps4dod 1.0.0.5 for two minutes. Save another report. You can stay here for display only.

## Optional Pro 3D test

The experimental driver targets 64-bit Direct3D 11 via DXVK and RADV, and Vulkan. It defaults to CPU desktop composition. There is no 32-bit, Direct3D 12 or OpenGL acceleration in this kit. A working desktop alone cannot confirm 3D acceleration.

1. Cancel any pending 2D test. Check that the panel reports valid Gladius PS4F headers for all eight images. If **Install 3D test** is unavailable, check the panel message and keep your working driver.
2. **Install 3D test** replaces the active display driver. After installation, restart and confirm a stable **Stage 0** desktop on ps4gpu 1.1.0.0 for two minutes. Save a report before proceeding.
3. Save work, choose **Stage 8** and check the command succeeded. Restart once, wait at least one minute, then **Refresh** and **Save report**. On the first restart, display-only mode is expected. This queues full WDDM for the next driver load. Wait for a stable desktop and a current desktop confirmation. The paging test runs during the second start. If startup fails or the display is unstable, stop, choose **Stage 0** and restart. Use recovery if needed.
4. After a successful first start, restart again and wait another minute. Select **Draw test**. Look for successful 720p shader readback via DXVK and RADV. **Save report** before refreshing. Remove personal information before sharing reports.

## Recovery

To disable acceleration, choose **Stage 0** and restart once. This keeps ps4gpu in display mode. To restore the previous driver, boot into Windows Recovery, then Troubleshoot, Advanced options, Startup Settings and Safe Mode. In Device Manager open the display adapter, select Driver and use Roll Back Driver if available. Otherwise uninstall the affected display device and remove only its matching driver package. Check the saved report and driver version first. The original file is ps4gpu.inf for the Pro 3D test and ps4dod.inf for Pro display. Restart and verify Basic Display or the previous working driver.

## Source and notices

See the [source for this release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/tree/v0.4.0-pro.1) and [build instructions](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/blob/v0.4.0-pro.1/native/SOURCES.md). Pro RADV uses the revision and patches under Preparing the Pro x64 renderer. The original component list in ps4gpu/licenses describes the upstream distribution. This kit omits the Fat and Slim drivers and vkd3d-proton. Required notices and license terms accompany the drivers in ps4gpu. This is an unofficial noncommercial community build.
