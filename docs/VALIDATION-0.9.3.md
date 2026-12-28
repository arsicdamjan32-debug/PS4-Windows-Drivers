# Liverpool 0.9.3 verification record

December 28, 2026 | Windows x64 limited preview | Fat, Slim and Pro

## What was tested

The build host ran Windows 11 Pro 24H2, build 26100.2454. The graphics adapter used for application checks was a GeForce GTX 1080. The PS4 model fixtures, kernel test inputs and screenshots are simulated. No PS4 was connected. No kernel driver was installed on the host and no boot, certificate or firmware settings were changed.

| Area | Result | Scope |
|---|---|---|
| Three x64 kernel targets | Built | Fat and Slim ps4gpu 1.0.14.0, Pro ps4dod 1.0.0.12, Pro ps4gpu 1.1.0.9 |
| WDK package checks | Passed with warnings | InfVerif and Inf2Cat for three distinct packages. Four warning 1304 reports remain for shared DesktopRouter and AppRouter entries in the rendering INFs. No production signature or WHQL test. |
| Scanout and interrupt handling | Passed in simulation | 3,600 same-address publications, redundant refresh suppression, invalid and wrapped interrupt pointers, VSync tick arbitration, cancellation and desktop confirmation |
| DMA completion and teardown | Passed in simulation | Timeouts, coarse and frozen clocks, overlapping and disjoint moves, fill, late fences, unsafe CPU reuse and failed recovery |
| Native helpers | Passed | 212 application setting checks plus x86 and x64 loader and translation layer contracts |
| Driver selection and recovery | Passed in simulation | 24 first-install and 3 manual cases per PCI ID, changed PnP state and upgrades. Separate stage tests covered 212 all-model and 140 Pro-only cases. Signing actions used mocks. |
| Installer inputs | Passed | 102 model-specific manifest entries. Stale, duplicate, incomplete and foreign inputs rejected. |
| Installed files and shortcuts | Passed in private installer | 97 of 97 files, repair, missing-runtime shortcut selection and removal. Intentional mismatch reported 96 of 97 and exit 12. Recovery returned to 97 of 97. The release and private payload manifests matched. |
| Packaged panel | Passed on host | 1,005 self-test checks and Compact self-test. Separate activation harness covered 22 checks. The private installer uses a different app ID and skips elevation. A regular UAC installation still needs testing. |

See the [build instructions](../setup/README.md) and [driver engineering review](../ENGINEERING.md) for dependencies, compatibility and physical tests. The bundled x86 and x64 renderer files match the pinned 0.9.0 input. This update changes the miniports, stage handling, panel and installer. INF changes are limited to DriverVer. The read-only escape interface is unchanged.

## Graphics evidence

| Route | Windows host evidence | Remaining console test |
|---|---|---|
| Display and desktop | Simulated device and startup state | GOP handoff, moving desktop, measured HDMI timing, sleep, resume and recovery on each ID |
| OpenGL via WGL and Vulkan | x86 and x64 probes on the host | Check adapter ID, rendered pixels and presentation in each process architecture |
| Direct3D 11 | x86 and x64 host drawing and software comparison | Verify the correct console adapter, feature level and presentation |
| Direct3D 9 | Registration and loader checks | Game rendering and presentation |
| Direct3D 12 | x64 host probe | x64 console rendering and presentation. No x86 D3D12 package. |
| Geometry Dash | No console launch test | Check the executable architecture, run the corresponding OpenGL probe, then save Last launch if the game exits |

A software pass, an active desktop, or a saved Stage 8 request alone cannot confirm hardware rendering. Record the actual adapter and live D0 state with each draw result. A nominal refresh value of 1 Hz cannot establish the measured HDMI cadence.

## CPU and HUD checks

The table distinguishes checks available in this build from acceptance work that still needs hardware or a separate test. A simulated result cannot measure gaming performance.

| Case | Evidence and limit |
|---|---|
| CPU-01, 02, 03 | Device fixtures and host CPU enumeration cover model selection and missing readings. Only visible processors receive tiles. Clocks are estimates. Resume and topology changes need a console run. |
| CPU-04, 05, 06, 07 | Core history, process CPU time, manual scene and cache labels and provider availability are visible. A hot core cannot identify a particular game thread. The shader view reports module names and cache file activity on request. Compiler worker counts, bottleneck classification and automatic separation of shader startup are unavailable. |
| CPU-08, 09, 10, 11 | Ownership checks cover directly launched process settings. Access refusal and retry have simulated coverage. A launcher handing off to a child is unsupported. Protected games, PID reuse and topology changes need live checks. |
| CPU-12, 13, 14, 15, 23 | Mock plan tests cover conflicting requests, manual changes, restore failures and recovery. Test AC changes, missing plans, concurrent users and termination at each journal boundary on a disposable installation before relying on recovery. |
| CPU-16 | Saved firmware settings are read-only. There is no verified fan write, live fan speed, thermal clearance or forced Pro clock. |
| CPU-17, 18 | Bounded logging, dropped records, incomplete trials and a higher average with worse P99 have simulated coverage. Repeat on a slow or full volume and with a busy real game. |
| CPU-19, 20, 21 | CSV replay is read-only. It cannot apply a profile or alter the live device. Cross-model preset migration, 4K, mixed DPI, controller disconnect and keyboard recovery still need tests. |
| CPU-22, 24 | Game and panel CPU costs are separate. Measure HUD overhead, long-session memory and handles with the panel, launcher and game active on the same console. |

### Repeating a timing test

Launch the game executable directly. In **CPU > Test > Settings** choose 20, 60 or 180 seconds. Record A and bring the game to the foreground within 30 seconds. Allow three seconds of warm-up. Mark a slowdown with **Ctrl+Shift+K**. Repeat B in the same launch with the same target, scene, cache label, power and profile. Change HUD visibility between runs to compare its cost. A single pair and the 3% descriptive threshold cannot establish a performance gain. **Ctrl+Shift+O** toggles the HUD, **Ctrl+Shift+M** opens its settings and **Ctrl+Shift+L** toggles CSV logging.

A synthetic 180-second run contained 15,000 intervals. Equal time windows produced 100, 100 and 50 presents per second. P99 increased from 10 to 20 ms and mean game CPU cost per present from 10 to 20 ms. These values describe the input fixture only.

| Case | Timing policy and limits |
|---|---|
| STAT-01, 02, 03 | No complete interval means unavailable timing. Timestamps of 0, 10, 30 and 60 ms produce 50 FPS and a 20 ms median. |
| STAT-04, 05, 06, 07 | Duplicate or reversed timestamps flag a discontinuity. Mixed timing sources invalidate comparison. No general event reordering or cross-clock correlation. Resume needs a live check. |
| STAT-08, 09, 10, 11 | Continuous stalls are retained. Detected gaps break the interval chain. Multiple swapchains within one source can still be ambiguous. Warm-up and manual labels do not classify a loading screen. |
| STAT-12, 13, 14 | Equality meets the deadline. P95 requires 20 intervals, P99 and 1% low require 100, and 0.1% low requires 1,000. Invalid baselines cannot produce a paired verdict. |
| STAT-15, 16, 17 | Conflicting changes are marked as tradeoffs. This version compares one pair at a time. A full trial buffer records loss and invalidates comparison. Repeated live ring wrap under load remains a device test. |
| STAT-18, 19, 20 | Partial trials remain visible. Exports retain raw performance-counter ticks and frequency. Read-only imports cannot participate in a live comparison, even when reopened twice. |

## Before a console run

Back up the installation and prepare recovery media. Follow [INSTALL.md](../INSTALL.md) and the [Pro guide](../PS4-PRO.md) or [Fat and Slim guide](../ACCELERATION.md). Save the report before changing an older driver. On an interrupted Stage 8 attempt, use the offered Stage 0 recovery path and confirm desktop activity before updating. Stop if the driver cannot confirm startup, the screen goes blank, or an unresolved display transfer is reported. Keep the boot guard intact. Review reports for personal information before sharing them.
