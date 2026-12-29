# Liverpool Graphics 0.9.5 for Windows x64

This is a local development build. It has no physical PS4 acceptance and has not been published as a release. The reported Pro power-off remains under investigation. See [the development verification record](docs/VALIDATION-0.9.5.md) before testing.

Use **Liverpool-Setup-v0.9.5-x64.exe** for PS4 Fat, Slim and Pro. The ZIP contains the same installer. Extract it first. The source archives on GitHub are for developers.

## Install the panel

1. Use Windows 10 x64 build 19041 or later, or Windows 11 x64. Save your work. Exit any older Liverpool instance from its tray menu.
2. Compare the EXE's SHA-256 with the release checksum using Get-FileHash in PowerShell. This community test build is unsigned. Run the EXE normally and approve the Windows administrator prompt only if you trust the verified build.
3. Check the console or panel-only message. Keep **Create a desktop shortcut** selected. Starting in the tray at sign-in is optional and applies to all users.
4. Click **Install**, then **Finish**. Setup installs the app and local driver packages under Program Files. It does not change the active driver, boot settings or trust stores.

Open **Liverpool Graphics** from the desktop or Start. The panel's X button hides it when the Windows tray is available. **Left-click the tray icon once** to bring it back. Opening the shortcut again restores the existing window. Right-click the tray icon for profiles, GPU setup, overlay controls or **Exit**. Alt+F4 also exits. If the Windows shell has no tray, X closes the window.

The full panel needs .NET Framework 4.8 and Windows graphics components. When the runtime check fails, shortcuts open **Compact**, a limited native launcher. Restore the missing Windows components and rerun Setup for the full panel, tray and driver controls. Windows PowerShell 5.1 with its signing and catalog commands is required for driver changes.

## Change the display driver only on your console

**Experimental drivers can freeze Windows or leave HDMI blank.** Make a backup, save a report and prepare a recovery USB with Safe Mode access first. Physical PS4 operation and game performance are unverified.

- On a detected console, the final launch option opens **GPU setup**. You can also use **Start > Liverpool Graphics > GPU setup** or **Home > GPU setup**. Review your model, firmware and Test Mode status. This separate action checks the actual adapter again before offering a driver. Confirming a driver installation can create a locally trusted test certificate.
- For a first installation use the display option first. **Install + Stage 8** is an optional experiment on eligible systems. For an older ps4gpu, follow the **Return to Stage 0** prompt before updating. Follow the restart prompts and allow two minutes for desktop confirmation.
- **Requested 8** only records a request. If startup is unconfirmed, save a report instead of repeating the request or rebooting in a loop. Verify live WDDM in D0 and run the graphics tests before trying a game.
- See the [all-model recovery guide](ACCELERATION.md) or [PS4 Pro guide](PS4-PRO.md). This release includes new kernel binaries. Fat and Slim use ps4gpu 1.0.16.0. Pro uses ps4dod 1.0.0.14 for display or ps4gpu 1.1.0.11 for the optional rendering test. Do not mix drivers, stage scripts and panels from different versions.

The reported Pro power-off, Slim recovered display resets, game crashes and D3D12 readback corruption remain unverified on the new build. Use the [current validation record](docs/VALIDATION-0.9.5.md) to distinguish host checks from console evidence.

## If the console froze before the panel opened

Boot Safe Mode using your prepared recovery route. Before removing the failed driver, run the bundled read-only collector from the installation folder in Windows PowerShell 5.1. Save to a writable folder, for example the desktop.

~~~powershell
$report = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Liverpool-startup.txt'
powershell.exe -NoProfile -File '.\native\collect-startup.ps1' -OutputFile $report
~~~

The collector preserves existing reports. Choose a different output filename if that file already exists. It reads allowlisted startup receipts and recent system-event metadata. It does not load the graphics driver or change boot policy, registry values, trust or hardware settings. Review the output before sharing it. Missing events or a missing bugcheck do not establish the cause of a hard freeze. A forced-shutdown event alone does not identify a driver fault. Then follow the model's recovery guide and confirm a stable Stage 0 desktop before any further test.

## Check the game's architecture and graphics API

Open **Gaming > Advisors > Runtime details** to inspect known inherited graphics overrides. The view and saved report show names and set/unset state, with values hidden. Liverpool clears forced GL version variables for its children and preserves the listed Vulkan driver and layer overrides. External launches retain their own environment. A forced OpenGL 4.6 string or a present Vulkan loader file cannot establish API support.

Use **Games > Check game** on the actual executable. Run **Graphics tests > Run x86** for a 32-bit game. A D3D9 game now receives a dedicated D3D9 HAL draw, readback and presentation test before a verified launch. Passing x64 OpenGL, Vulkan or D3D11 does not validate a 32-bit D3D9 game. Save the report with the D3D9 result and **Last launch** details if it exits. A failed D3D12 pixel comparison remains a failure, with additional mismatch information in this version. No runtime installer or local graphics wrapper is installed automatically.

## If an earlier panel showed “Setup returned 1”

Exit the old panel from the tray, run this installer once and open **Home > GPU setup**. This updates the panel without reinstalling the display driver. Keep the existing driver in place while checking its status.

- If **Display driver** shows **Driver started**, Windows has started the driver. Hardware rendering has its own status. Keep the desktop active for two minutes, refresh and select **Save report**.
- If a previous Stage 8 attempt did not finish, save the report first. Select **Return to Stage 0** if offered. Restart once only after the panel confirms that Stage 0 was saved. Wait two minutes on the desktop and check the panel again. Do not repeat the failed test.
- If the adapter is missing, the service or version differs, or Device Manager reports a problem, save a report and record the Windows problem code before restarting or making any further driver changes.

The report can include the last matching Windows driver update from the end of the SetupAPI log. This historical record excludes paths, command lines and device instance strings. Save the report before exiting the panel to include any installer step and error from this session. Review it before sharing.

## CPU and profile recovery

Close the game first. Check **CPU > Changes / Restore** and undo any remaining session changes. If Liverpool closed unexpectedly, reopen it before uninstalling. It checks for a pending plan restoration and can pause profiles while keeping your settings. If the previous plan is missing or Windows refuses to restore it, select a working plan in Windows Power Options. Then retry **CPU > Clocks > Restore Windows plan**. Keep the pending record until recovery succeeds.

The optional plan choice affects every application until the trial ends. It uses an existing plan on AC. It cannot force 2.1 GHz or change firmware fan limits. Use **Clean launch** for a game without the saved profile. To remove files from a managed CPU OpenGL test, use **Check game > Undo CPU OpenGL** before uninstalling.

## Repair and removal

Exit Liverpool, then rerun the EXE to restore packaged files or change shortcut options. The installer leaves older portable folders alone. To remove the installed app, use **Settings > Apps > Liverpool Graphics > Uninstall**. This preserves game profiles under %LOCALAPPDATA%\Liverpool, any active Windows drivers and local test certificates. Use the recovery guide to roll back a driver separately before removing the panel. Removing the app alone cannot restore a failed display driver.

This unofficial community package uses [Inno Setup](https://jrsoftware.org/isinfo.php). Driver notices and third-party license files are installed with the package. The [0.9.4 release](https://github.com/arsicdamjan32-debug/PS4-Windows-Drivers/releases/tag/v0.9.4-test.1) contains the corresponding source for the unchanged vkd3d-proton binaries. Use the checksums that match your installer version.
