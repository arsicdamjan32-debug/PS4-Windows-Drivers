# Liverpool 0.9.5 prerelease verification

## Scope and release status

This 0.9.5-test.1 prerelease was built on December 29, 2026. It contains reproducible software corrections and clearer recovery diagnostics. It has no physical PS4 acceptance. GitHub release assets include checksums and a verification summary for the packaged files.

The reported PS4 Pro symptom is a complete console power-off during the restart that enables full WDDM. There is no reported blue screen or bugcheck. No new report from that failure or hardware trace was available for this update. Its cause remains open. The earlier reports cannot establish what happened in this build.

Keep the existing recovery route. On a console that already powered off, collect the retained startup report from Safe Mode before removing the driver or making another full-WDDM attempt. The collector reads records and event metadata. It does not load a GPU driver, change boot policy, clear startup guards or apply tuning.

## Defects corrected

| Severity | Component | Files and symbols | Reproduced cause | Result to verify |
|---|---|---|---|---|
| High | Kernel startup confirmation | native/stage.py, RecordClear, Ps4ConfirmStageRecord, GuardConfirmStartDurable | Registry failures could be ignored while the driver announced a healthy startup. An older confirmation in the same boot could also allow an orderly stop to refund the failed attempt's guard count. | Propagate the original failure, verify record absence, restore the count after guard-clear failure and retain it through stop. Report rollback uncertainty separately. |
| High | Kernel teardown | native/lifecycle.py, Teardown, LvpWddmRelease | WDDM could release Node0Fence before the graphics-engine halt writes. A bounded drain can expire with GFX fence work pending. | Issue the existing graphics and SDMA halt operations before releasing the shared fence allocation. |
| High | Panel recovery guidance | src/Startup.cs, src/Checks.cs | Live WDDM flags could replace current failed-startup guidance with advice to run GPU tests. | Preserve live-state text and prioritize the current failure with report and Stage 0 recovery guidance. |
| Medium | Installation progress | src/DriverProgress.cs | A fixed-height ellipsis label concealed longer error details. | Error details are selectable, scrollable and available for copying. |
| Medium | Recovery diagnostics | native/collect-startup.ps1 | Separate provider groups and missing shutdown markers obscured the Windows shutdown sequence. | Merge allowlisted event metadata into a bounded UTC timeline with milliseconds and record IDs. |
| Medium | Driver removal | native/uninstall.ps1, native/uninstall.cmd, native/family.py, setup/build.py | Removal errors could be ignored and rebuilds could restore an older helper. | Check package and service command results, reject an unverified inventory and preserve the canonical scripts during packaging. |
| Medium | Stage and removal launchers | ps4gpu/set-stage.cmd, native/uninstall.cmd | Elevation detection depended on a service, and quoting or pause behavior could obscure child failures. | Validate stage input before elevation, check the administrator token, wait for the child and preserve its result. |
| Medium | Pro 2D action | src/Panel.cs, src/CopyActionChecks.cs | An elevated helper could overlap another action or complete after the panel closed. | Reject overlapping requests, restore controls and ignore completion after disposal. |
| Medium | Graphics diagnostics | src/GraphicsEnvironment.cs, src/Advisors.cs, src/OpenGL.cs | Inherited graphics overrides and loader file presence could be difficult to distinguish from verified API support. | Show bounded set/unset details and child handling without raw environment values. Test both GL version overrides explicitly. |

These corrections do not establish a frame-rate gain or the cause of physical power-off. The teardown fixture models the existing MMIO writes. It does not prove that the hardware has acknowledged a halt.

## Supplied Slim reset report

The user supplied a duplicated copy of one report for Slim CUH-2215B, Belize 2, system software 12.50, PS4-EDK2 v1.0.6b8, Windows 10 IoT Enterprise 22H2 and ps4gpu 1.0.2.0 at Stage 8. It reports seven recovered Display 4101 events between 5:25 and 6:08 AM. No incident date was supplied. It also reports Vulkan device loss during Eden Nightly 8aeb5cdd3d-master with Mario Kart 8 Deluxe 1.0.0, resets in forced-version OpenGL runs and occasional resets during ordinary desktop use. No original emulator log, event export, GPU trace or dump accompanied the pasted report.

The report identifies upstream ps4gpu 1.0.2.0. This project labels its local family build 1.0.16.0. These labels do not establish source ancestry, chronological ordering across projects or a fix. The Vulkan run used no version override and remains an independent failure to investigate. Forced OpenGL 4.6 and GLSL 460 runs cannot validate native support. The reported temperature observation alone cannot establish or exclude a thermal cause. The Pro physical power-off and Slim recovered reset require separate acceptance results.

Liverpool removes both Mesa GL version overrides from its game and probe child environments. Applications launched outside Liverpool retain their inherited environment. Runtime details now list known override names, set/unset state and child handling. Raw values and unrelated environment data are excluded. No global environment changes are applied.

The package contains verified private x64 and x86 Vulkan loaders for tests and supported child-process fallback. It does not install a Windows-wide Vulkan Runtime. Loader file presence does not establish a working Vulkan device. A private-loader probe pass cannot silently validate a broken system loader for a verified game launch. The pinned Mesa, DXVK and vkd3d-proton binaries remain unchanged.

No TDR timeout or recovery registry setting is changed. The supplied reset remains open until console evidence validates submission, completion and recovery behavior.

## Build identities

| Target | Package version |
|---|---|
| Fat 1002:9920 and 1002:9922, Slim 1002:9923 | ps4gpu 1.0.16.0 |
| Pro 1002:9924 display | ps4dod 1.0.0.14 |
| Pro 1002:9924 optional WDDM | ps4gpu 1.1.0.11 |
| Panel and installer | 0.9.5-test.1 |

The INF changes update version and date only. Stage 0 remains the installation default. The stage script accepts the new versions and retains Stage 0 recovery for known earlier versions. The script hashes and installation catalog must be rebuilt together. There are no added IOCTLs, hardware register writes, firmware commands, tuning limits or required registry keys. Renderer binaries retain the pinned 0.9.0 kit hashes.

## Host verification

Kernel builds compile 168 translation units plus the CRT for each target, followed by PE checks. New C fixtures extract the actual generated startup-confirmation and teardown functions. Their fault cases fail against the previous behavior and pass with the corrections.

The final local family, Pro display and Pro WDDM builds pass PE checks. The integrated panel passes 1,083 checks with zero failures, and Compact self-test returns success. These graphics checks use the development PC's NVIDIA adapter and explicitly reject it as PS4 hardware. They do not establish console rendering. The installation manifest validates all 102 driver payload entries and the three current native panel helpers.

The private installer smoke test passes first install, repair, desktop and Start shortcuts, tray startup, Compact fallback, corrupted-file rejection with exit 12, restore and complete application removal. Independent SHA-256 checks verify all 103 installed files. The packaged panel passes 1,083 checks and Compact returns success. This smoke test uses a private non-administrative installer with the same payload manifest. It does not install a Windows driver or alter boot or signing policy. The published installer is the ordinary administrator installer.

The complete node-0 fixture runs actual generated GFX and SDMA submission functions for family and Pro WDDM. Each passes six groups and 1,000 deterministic mixed-root submissions, including deferred copies, ring pressure, VMID retirement and sequence wrap. Three temporary ordering mutations fail as expected. Its hardware interpreter remains a simulation and cannot reproduce the supplied Eden failure by itself.

The x64 and x86 UMD contract tests pass channel, backpressure, sequence-wrap and loader checks. Each attempts one million channel writes and verifies 150 selected presentation samples. Intentional bounded-queue drops are counted. These tests do not execute PS4 GPU commands.

Stage planning passes 235 simulated cases. Removal passes 13 command-result and inventory checks, seven simulated launcher cases and four harmless shell quoting cases. The stage launcher passes 20 simulated cases and 16 harmless shell cases. Signing plans pass for all three packages. Game routing passes 14 checks. Collector tests pass 17 startup and 26 power-event checks. Graphics environment diagnostics pass 35 focused checks in both general and Pro-only builds.

WDK InfVerif and Inf2Cat complete without errors for all three packages. InfVerif reports four existing warning 1304 messages for the legacy AppRouter and DesktopRouter HKLM entries in the two WDDM INFs. These have not been migrated. No WHQL or physical installation result is claimed.

Run these additional regressions alongside the existing checks in native/SOURCES.md and setup/README.md.

```powershell
& ./build/python/python.exe native/test-stage-record.py
& ./build/python/python.exe native/test-teardown.py
& ./build/python/python.exe native/test-node0.py
powershell.exe -NoProfile -ExecutionPolicy Bypass -File native/test-collect-power-events.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File native/test-uninstall-plan.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File native/test-stage-launcher.ps1
```

The recovery fixtures exercise both family and Pro source generation. The teardown fixture also covers the Pro display variant, partial startup, repeated stop and quiet teardown. Collector fixtures check exact provider and event-ID allowlists, the seven-day interval, per-provider caps, UTC ordering, invalid metadata, read failures, privacy and record disposal. The collector omits event messages, process names and payload fields.

Kernel-Power 41 and EventLog 6008 can be recorded at the following boot. Windows event timestamps show when Windows logged events. They cannot identify a physical power-loss cause.

For double-click collection, use native/collect-startup.cmd. It writes a new report in the current user's temporary directory and prints the full path. It never overwrites an existing report. An elevated Windows PowerShell session may be needed to read protected guard data. Missing permissions remain explicit in the report.

The legacy driver-removal helper currently requires a recognized English PnPUtil inventory. A localized or ambiguous inventory returns a failure before any package or explicit service removal. The ordinary app uninstaller continues to leave the active Windows driver in place.

## Console acceptance still required

- Obtain the retained startup receipt, full-WDDM request and guard generation from the failed Pro boot. Preserve unavailable or incomplete evidence.
- TODO(HW-VERIFY) Capture serial or KD output around the last completed initialization operation, the first failed operation and any failure unwind. Compare translated BAR, interrupt and firmware handoff resources with PS4-EDK2.
- TODO(HW-VERIFY) Verify actual GFX and SDMA halt completion before a DMA fence allocation is returned. Use the existing register definitions and a hardware trace before changing stop sequences.
- Verify each model's Stage 0 desktop and HDMI output independently. Full WDDM, D0/D3, adapter reset, surprise removal and restart need physical testing.
- Test OpenGL, Vulkan and Direct3D in the game's actual process architecture, with adapter identity and visible rendering. Existing loader and host fixtures cannot establish PS4 execution.
- Verify installer repair, recovery guidance and report collection on the stripped Windows image used by the console.

Fan writes, APU overclocking and new clock targets remain unsupported without a verified hardware interface. This update adds no such commands.
