# Liverpool 0.9.5 development review

The current update is documented in [VALIDATION-0.9.5.md](docs/VALIDATION-0.9.5.md). It fixes reproduced startup-confirmation and fence-lifetime ordering defects, improves failure guidance and preserves removal errors. Physical PS4 Pro power-off, full graphics acceleration and model-specific performance remain unverified. The following sections record earlier engineering work.
# Liverpool 0.9.3 engineering review and bring-up

This is an experimental development build for x64 Windows 10 build 19041 or later and Windows 11. No console, WHQL run, real driver installation, actual D3 transition or physical interrupt trace was available. Earlier sections below record previous versions and their limitations.

## 0.9.3 release decision

**Limited preview for all four PCI IDs.** The kernel binaries changed on December 28, 2026. The user-mode renderer binaries come from the checked 0.9.0 kit. The unsigned Windows x64 package is intended for controlled testing with recovery media. There is no physical acceptance for any model, rendering API or performance claim. A working picture or a previous 0.9.2 installation cannot establish those results.

| Severity | Driver | File or symbol | Root cause | Expected gain |
|---|---|---|---|---|
| Critical | WDDM SDMA | native/fences.py, native/ps4_sdma.h, native/blit.py | CPU reuse could race an unresolved DMA operation or a failed reset. | Keep affected writes blocked until verified completion or quiescence. Preserve failures across paging and adapter recovery. |
| Critical | Pro display | native/gladius_sdma.h, GlSubmit and GlQuiesce | A late fence could reach the screen after a failed move or fill. A reset reader could outlive a mapping. | Separate scratch and display work, guard unmapping, refuse unsafe fallback and expose copy state 9. |
| High | WDDM scanout | native/lifecycle.py, WddmLiverpoolFlipKick | An address-only refresh limit could suppress a new primary for up to 250 ms. | Treat new primary generations separately. Only suppress redundant maintenance at the same address and sequence. |
| High | Interrupt and timing | native/lifecycle.py, LvpIhDrain and Ps4TryTimerTick | Invalid pointers could extend a drain. Timer and hardware ticks could overlap. | Limit interrupt work to the captured aligned range. Recheck progress after acquiring the tick gate and cancel the adapter timer before teardown. |
| High | Display confirmation | native/family.py, native/lifecycle.py | Empty updates and elapsed time could look like a working desktop. | Require visible D0 activity, at least 32 presents and 60 seconds. Only confirm a settled primary. Time alone cannot satisfy the gate. |
| High | Setup and recovery | ps4gpu/set-stage.ps1, src/Install.cs, src/Startup.cs | Boot records, PnP binding and a stage request can change independently. | Recheck ownership, block stale requests and retain explicit Stage 0 recovery for recognized failed starts. |
| Medium | Pro copy | native/gladius_sdma.h | The ordinary interrupt clock can advance in increments larger than the 5 ms polling budget. | Check the precise clock and cap stalls at 2,500 two-microsecond iterations even if the clock stops. Preemption can still extend wall time. |
| Medium | Panel and HUD | src/MetricWriter.cs, src/CpuCapture.cs | Synchronous CSV output and hidden chart updates compete with foreground work. | Bound the CSV queue, count dropped rows and skip hidden chart work during CPU-only capture. |

### Interfaces, compatibility and recovery

- Fat 1002:9920 and 1002:9922 and Slim 1002:9923 use ps4gpu 1.0.14.0. Pro 1002:9924 uses ps4dod 1.0.0.12 or the opt-in ps4gpu 1.1.0.9. Each INF changes DriverVer only. The existing 64-byte query and 256-byte diagnostics escape contracts below are unchanged. No added IOCTL, device IDs, required registry keys, firmware commands, fan writes or overclocking.
- Stage 0 remains the driver default. A clean first install can explicitly ask for Stage 8 on eligible hardware. A saved request, the durable startup record, a queued restart, live D0 and a successful draw are distinct. The panel and script require a matching boot and a confirmed, idle or recovered Stage 0 desktop for a later request. Never delete startup guards. See INSTALL.md and ACCELERATION.md before updating.
- Display-only recovery preserves the firmware framebuffer on a normal stop. Release clears the surface only after shutdown and only when reuse is safe. A missing exact completion for a submitted screen transfer suppresses further copies. State 9 is a failure to investigate. Save a report and stop testing before changing drivers.
- CPU scheduling applies to the directly launched process. Restoring a changed setting checks the same process lifetime and effective state. The optional existing-plan selection affects Windows system-wide until game exit or restoration. Recovery checks the journal when Liverpool reopens. A launcher handing off to another process, concurrent users, forced power loss and plan deletion still require physical verification. No process injection or resident service is used.
- The optional WDDM software tick targets the existing nominal cadence. It does not program HDMI. The monitor, DWM activity, game presents, firmware scanout and GPU execution need separate checks. A value of 1 from Windows can indicate an unspecified refresh.

### Build evidence and limits

The Windows 11 Pro 24H2 host was build 26100.2454. The x64 miniports were compiled with the pinned LLVM, WDK and SDK inputs in native/SOURCES.md. InfVerif and Inf2Cat from 10.0.22621.0 passed all three distinct packages. Four warning 1304 reports remain for the shared DesktopRouter and AppRouter AddReg entries in the two render packages. Catalog generation is an unsigned package check. The release has no production driver signature or WHQL certification.

The native simulations exercised 3,600 same-address publications, invalid interrupt pointers, both clock paths, DMA failure, late fences, reset and teardown. The panel tests use simulated PS4 identities and a separate Windows host graphics adapter. Physical HDMI, MSI delivery, boot recovery, D0/D3, error handling under contention and game speed remain open. The host is unsuitable for console conclusions. The checklist below describes the evidence needed to promote each route.

## Historical 0.9.0 driver and launcher changes

| Severity | Driver | File or symbol | Root cause | Expected gain |
|---|---|---|---|---|
| High | WDDM startup | native/stage.py, native/ps4_recovery.h | PnP can start the driver before setup writes a first request. A previous guarded attempt can survive a reset. | Recheck a matching clean installation during desktop confirmation. Archive a matching attempt only on explicit, stable Stage 0 recovery. |
| High | WDDM presentation | native/blit.py, native/ps4_blit.h | Mapping CPU surfaces and waiting per rectangle adds work for small updates. | Batch up to eight validated damage windows on SDMA1. Preserve padding and exact changed regions. |
| High | WDDM completion | native/fences.py, native/ps4_fence.h | Polling a slow copy wastes CPU and can overlap device teardown. | Use trap wakeups where supported, bound waits and drain users before teardown. |
| High | All displays | native/handoff.py, native/ps4_scanout.h | Cached flip and inherited display state can become stale. | Clear per-start state and verify resources and GOP geometry before accepting a desktop. |
| High | Mesa and graphics tests | native/gladius-gl.patch, native/gladius-radv.patch, src/Dx12Probe.h, src/VulkanDraw.h | Loader availability and adapter enumeration alone can hide rendering failures. | Validate model inputs and require rendering, presentation, readback and adapter evidence in the appropriate bitness. |
| Medium | Frame sampling | native/ps4_frame_channel.h, src/PresentChannel.cs, src/FrameCsv.cs | Missing ETW permissions can hide OpenGL or Vulkan timing. | Use a bounded, per-launch ring for matching presents and keep ETW as a fallback. |

**Interface and package changes.** The 64-byte IOCTL_PS4GPU_QUERY (0x83346000) remains available. IOCTL_PS4GPU_DIAGNOSTICS (0x83346004) uses a packed 256-byte ABI 2 request through the same read-only D3DKMT private escape. Set Code, Version and Bytes and zero all other bytes. See native/ps4gpu_ioctl.h for capability bits, handoff, interrupt, present, flip, SDMA wait, timeout, fallback and submit counters. Reject malformed replies and discard counter deltas across restarts or power changes. No tuning IOCTL or fan control is exposed.

Hardware IDs are unchanged. Fat and Slim use ps4gpu 1.0.13.0, Pro uses ps4gpu 1.1.0.8 or display-only ps4dod 1.0.0.11. WDDM packages now include x64 and x86 GL, Vulkan and D3D9/11 routes and x64 D3D12. The installer and stage script must match these packages. Stage 0 remains the safe default. The installer writes the stage last. Ps4GpuInstallArm records an eligible first request. Only the kernel may queue full WDDM. Ps4GpuRecoverArm identifies an explicit reset. Ps4GpuLastAttempt preserves a 24-byte archive after a confirmed recovery. Engine step 15 reports the archive operation. Partial or mismatched records block automatic retirement. Never delete guard values by hand. The Pro desktop defaults to DwmForceCpu=1. Changing desktop preference affects subsequent Windows sessions. InfVerif 1304 remains for the shared DesktopRouter and AppRouter registrations.

**Verification.** Run the steps in native/SOURCES.md, including both UMD architectures, simulated stage and signing cases, WDK catalog generation and both extracted panels. The host stress tests exercise the algorithm with simulated hardware. They cannot measure console frame rate. The companion checks compile shaders ahead of time. The 0.9.0 Pro 2,100 MHz policy option was retired in 0.9.3. Saved firmware settings are read-only.

**TODO(HW-VERIFY)** Collect the translated BAR, message interrupt, PS4F and inherited CRTC/POST evidence for each PCI ID. Check the per-boot request, desktop confirmation, queue, live D0 and first draw over KD. Compare V_UPDATE, flips and DWM cadence against measured HDMI timing. Exercise SDMA timeout, removal, TDR, D3/resume, Stage 0 recovery and loss of video. Test x86 and x64 game launches separately and capture frame-time CSV under an identical workload before claiming any speedup. Leave all thermal controls in firmware. See the hardware checklist and sources below.

## v0.8.4 driver and launcher changes

| Severity | Driver | File or symbol | Root cause | Expected gain |
|---|---|---|---|---|
| High | Pro WDDM 1.1.0.7 | native/render.py, Ps4ConsumeFactoryStart | A clean first boot has no earlier confirmed start count. Check for a freshly prepared generation at entry and verify that the guard, attempts and count are absent after activation. | A first request can reach display preflight while full WDDM remains deferred. |
| High | WDDM scanout | native/family.py, test-frame-copy.c | Transfers could exceed a row or aperture. Timeout closure survived subsequent successful paging initialization. | Reject unsafe spans, avoid CPU fallback on eligible partial updates and resume copies only after a fresh successful initialization. |
| High | SDMA | native/family.py, test-engine.c | Coarse system time ticks extended the bounded wait for a stalled fence. | Bound timeout work on a stalled clock and still detect late completion. |
| Medium | All displays | native/ps4_pixels.h, family.py | Partial write-combined rows and channel conversion could issue extra small stores. | More aligned stores while preserving padding. No measured console FPS gain yet. |
| High | Installer | src/Install.cs, ConsoleDevice.cs, Startup.cs, Setup.cs | The first-install choice was only a reminder and Windows can omit a device class on Code 28. | Select an eligible first Pro request and distinguish missing software, a failed driver and a live GPU. |
| Medium | CPU and HUD | src/Cpu.cs, Frames.h, Hud.cs | GPU readiness blocked CPU testing. Games that skip DXGI could leave the HUD blank. | Test a short-lived process independently. Fall back to PID-filtered DxgKrnl Present v1 events after three seconds. |

The display INF versions are 1.0.12.0 on Fat and Slim, 1.0.0.10 on Pro display and 1.1.0.7 on Pro render. The INF defaults to Stage 0. The panel can publish an opt-in request only after PnP selects the expected package on the same instance. The new optional display class DWORD Ps4GpuInstallArm mirrors the request token for a first-install receipt. It explains why a request can predate desktop confirmation. It never authorizes a kernel start. The normal request token, timestamp and receipt are flushed before writing Stage 8 last. Only the driver can publish the full-table arm. Existing state uses the guided path. There is no change to the v1 IOCTL contract or the hardware IDs. InfVerif warning 1304 applies to the existing machine-wide DesktopRouter and AppRouter registrations.

The HUD records present_source in CSV. DXGI takes precedence when both providers emit. The measured PID may be a launcher. Use the actual game executable for comparisons. CPU policies are process-local and use only Windows scheduling and power preferences. The CPU test verifies readback. It cannot establish performance gains. The cooling page reuses the existing KMT sample. Missing or zero RPM remains unavailable.

TODO(HW-VERIFY) Capture the first installation and post-restart SetupAPI, KD and Liverpool reports with the same display instance and a matching PS4F table. Test both live PnP start and deferred Code 14. Verify the first confirmed queue and second-boot D0 state. Record each x64 API test separately, then compare CSV frame tails with the same scene and cache state. Verify D3, resume and removal while partial transfers are pending. Check ETW denial, PID changes, unplug, black-screen recovery and Stage 0 cancellation. Firmware sources Ps4Pkg/Drivers/Ps4HvDxe/HvFan.c, Library/Ps4FanLib/Ps4FanLib.c and Include/Library/Ps4ConfigLib.h define the fan loop and boot-time settings. A documented runtime interface with ownership, limits and recovery would be required for Windows fan writes. No new fan, clock, voltage or EC commands were added.

## v0.8.3 driver and launcher changes

| Severity | Driver | File or symbol | Root cause | Expected gain |
|---|---|---|---|---|
| High | Pro WDDM | native/render.py, Ps4ConfirmQueue | A valid display probe could arm the next boot before desktop confirmation. Hold the token in memory and recheck the request and guard at confirmation. | A canceled or unconfirmed preflight cannot authorize a new full-table boot. |
| High | Launcher | src/Startup.cs, Setup.cs | Saved stage and live acceleration were easy to confuse. Match current engine, receipt, guard, startup and live state. | Avoid repeated requests and blind restarts. |
| High | GPU tests | src/OpenGL.cs, Vulkan.cpp, DxProbe.h, Library.cs | A working software renderer or another adapter could mask the missing PS4 route. Check PS4 identity and API-specific work in separate processes. | Fail before a profiled game launch when its required hardware test fails. |
| Medium | All displays | native/ps4_pixels.h and family.py | Odd-pixel starts lost aligned stores. Packed scans issued separate row copies. | Less per-row overhead without changing padding or cache policy. Console throughput remains unmeasured. |

The Pro 1.1.0.6 engine record uses step 9 with STATUS_PENDING until desktop confirmation. Step 9 with STATUS_SUCCESS represents a queue result. The complete restart decision still requires matching records. No new IOCTL, register access, thermal limit or firmware command was added. INF driver versions and the payload manifest changed. The stage script checks the new package versions. The panel also understands the previous Pro 1.1.0.5 and Liverpool 1.0.10.0 startup records. The reminder is a local user file, grants no privileges and expires after 48 hours. The existing v1 telemetry ABI and registry layout remain intact. The CSV appends game_gpu_pct. Pro desktop composition remains on the CPU by default.

Run the model, engine, stage, signing-plan, WDK and isolated loader checks in native/SOURCES.md. Run both extracted panels with --self-test and a writable absolute log path on a development PC. The test rejects the development GPU in PS4 mode. The Compact edition takes --self-test alone. These checks do not install a driver.

TODO(HW-VERIFY) Collect the 42EDK II POST surface, translated BAR and interrupt resources, active CRTC timing and KD trace at each of the two Pro starts. Compare the first step 9 result with desktop confirmation, then check that a Stage 0 cancellation survives restart. On a successful boot verify matching D0 state and PS4 adapter identity, run each API readback and compare per-game engine samples against an ETW capture. Test resume, loss of HDMI and Safe Mode recovery on each model. No physical console or game result is claimed.

## v0.8.2 Pro startup and game testing

The panel and the stage script use the same lock and verify the saved values. The driver key now contains optional Ps4GpuRequestTime and Ps4GpuResetTime (UTC FILETIME, QWORD) and Ps4GpuRequestArm (DWORD). These are evidence for the panel. Only the kernel may queue full WDDM. The driver reads the active generation's UnconfirmedStarts through the prepared handle at DriverEntry. Full entry requires a valid zero count, a valid arm and no partial or complete attempt record. The first display-only boot rechecks the request and a durable count of one after probing the inherited surface. It publishes and reads back the arm only when the existing BAR, interrupt, POST and timing checks pass. No new hardware access or IOCTL is required.

The existing 24-byte engine record now reports Pro request or guard failures at step 12, missing message interrupts at 13 and incompatible POST or scanout at 14. Steps 10 and 11 cover BAR and timing. Export the NTSTATUS, boot times and hardware resources before returning to Stage 0. TODO(HW-VERIFY) Compare the actual Pro translated interrupt descriptors, BAR5 range, POST geometry and read-only CRTC totals with the 42EDK II handoff and capture the first failing stage over KD. No physical test has confirmed full WDDM, game performance or a fix for an access violation.

The optional CPU OpenGL comparison uses the same two x64 libraries as the isolated test. Check game creates an undo receipt in the game folder. No system loader, ICD registration or graphics override is installed by that comparison. Undo the comparison before testing the hardware ICD.

## v0.8 graphics and startup checks

The shared WDDM overlay initializes the frame-copy mutex in LiverpoolGpuStartup before paging starts. The rectangle path rechecks closure after acquisition. native/test-frame-copy.c simulates a timeout while another caller waits. No change to the IOCTL ABI, register sequences, firmware checks or DWM routing. The Stage 8 gate now requires ps4gpu 1.0.10.0 or Pro 1.1.0.5. Previous WDDM installations retain Stage 0 recovery. Pro DWM still defaults to CPU composition.

| Severity | Area | Location | Change or remaining risk | Expected gain |
|---|---|---|---|---|
| High | WDDM | native/family.py, liverpool_wddm.c | Eliminate first-use lock publication race | Prevent concurrent use of a partially initialized FAST_MUTEX |
| High | OpenGL | native/gladius-gl.patch, stw_framebuffer and WGL target | Per-surface timing, bridge recovery and softpipe on failed GPU open | Avoid losing frames and exposing zero formats on a failed GPU open |
| High | RADV | native/gladius-radv.patch, Win32 WSI | Separate fallback state by swapchain, defer GDI buffers, skip hosted composition setup | Avoid unused full-size copies and cross-window slowdowns |
| High | D3D11 | src/DxProbe.h | Verify live WDDM, D0, FL11, adapter identity, DXVK and RADV before reporting PS4 success | Distinguish CPU fallback and failed hardware presentation |
| Open | SDMA | LvpFrameCopyBatch | Coarse sleep granularity can extend timeouts. Outstanding DMA requires verified fencing before CPU fallback | TODO(HW-VERIFY) Trace fence completion, actual elapsed time, recovery and D0/D3 before changing timeout behavior |

The panel launches isolated x64 children with a 20 second deadline. src/OpenGL.cs checks a GLSL 1.10 draw and two swaps. src/Vulkan.cpp checks the System32 loader and reads back a command buffer fill. This is separate from hosted DXVK, which supplies its own RADV route. The Vulkan probe does not present a swapchain. src/DxProbe.h checks a windowed swapchain and present counters. Drivers can accept presents without visible scanout. WARP and softpipe are explicit software comparisons. The optional software ZIP is never staged by either INF. Its private frontend identifies itself to the paired WGL DLL. PS4_GL_GDI=1 and LIBGL_ALWAYS_SOFTWARE=1 are temporary child-process choices for the Pro ICD.

TODO(HW-VERIFY) Compare HDMI output, foreground and background window resizing, switch between two presenting apps, and test D3D11, Vulkan and OpenGL after sleep. Record results with the default profile and a trusted game build. Test normal, GDI and software launches independently. Compare CPU cost and dropped frames over the same time interval. No PS4 benchmarks are available.

## Display timing and game startup

The display-only DDI retains unspecified timing. The full WDDM driver keeps the existing 1080p firmware timing checks. PrimaryMode reads the active primary target, then the path, then DEVMODEW. Clone ambiguity and unknown rates are explicit. DWM counters sample desktop activity independently. No refresh override, new IOCTL, PCI ID or MMIO operation was added.

The display-only WC fast path copies aligned 64-byte blocks with eight integer writes and preserves the CRT fallback for tails, misalignment and UC mappings. The WDDM ABGR conversion uses aligned pixel writes. TODO(HW-VERIFY) Compare copy duration and DWM frame delivery on the same firmware, image and monitor before claiming a speedup.

The optional Pro INF adds x64 OpenGLDriverName, OpenGLVersion and OpenGLFlags. The Pro WGL build reuses the existing Gladius topology and raster configuration from the RADV overlay. No WOW64 ICD is registered. The presentation worker retains its code for the process lifetime. A failed producer fence stops the queue before handing off the texture. TODO(HW-VERIFY) Confirm WGL swaps, the composition bridge, window resize, repeated context creation, D0/D3 and exit on Pro hardware. The host probe tests the PC's installed ICD. A successful swap request cannot verify HDMI delivery.

## Scope and inventory

The source repository is the Liverpool Git checkout. The reference distribution alongside the build and the pinned upstream trees under build are inputs. Upstream kernel symbol names below refer to driver/kmd after the overlays generated by native/family.py and native/render.py.

| Shipping project or input | Files and role |
|---|---|
| Fat 9920/9922 and Slim 9923 | ps4gpu/ps4gpu.inf, ps4gpu.sys 1.0.11.0, display-only start and guarded WDDM. ps4gpu/ps4-liverpool.patch plus native/telemetry.patch, adl.patch and family.patch. |
| Pro 9924 | Gladius/9924/ps4dod.inf, ps4dod.sys 1.0.0.9. native/display.py, gladius.patch, gladius_probe.h, gladius_packets.h and gladius_sdma.h. |
| Optional Pro 9924 render | Gladius/9924/Render/ps4gpu.inf, ps4gpu.sys 1.1.0.6. family.patch followed by gladius3d.patch. gladius-radv.patch for Mesa. gladius-gl.patch for x64 WGL and the D3D window bridge. |
| Build and release | Liverpool.proj, Build.cmd, CMakeLists.txt, native/build.py, family.py, display.py, render.py, catalog.py, adl.cmd, radv.cmd, gl.cmd, kit.py, pro-kit.py, verify.ps1. The upstream list compiles 168 kernel translation units plus CRT per target. The display-only legacy and experimental build modes are outside these kits. |
| Shared code | native/ps4_pixels.h, ps4_model.h, ps4_start.h, ps4gpu_ioctl.h and ps4_metrics.h. Firmware admission, start records, adapter counters and read contract. No new request queues or pool allocations in the kernel. |
| User software | src/Panel.cs and Shell.cs for UI, Library.cs, Cpu.cs, Setup.cs, Startup.cs, Cache.cs, Metrics.cs, Hud.cs, Cooling.cs, Tools.cs, Driver.cs and ConsoleDevice.cs. OpenGL.cs, Display.h, Gpu.cpp and Frames.h for DXGI, PDH, ETW and D3D11. Compact.cpp for the independent Win32 edition. Install.cs, Sign.ps1 and ps4gpu/set-stage.cmd and .ps1 handle privileged installation and stage changes. |
| Tests | src/Checks.cs, native/test.cmd, test-models.py, test-engine.c, test-frame-copy.c, test-gladius.c, test-start.c, test-query.c, test-frames.cpp, test-render.py, test-radv.py, test-radv.c, test-stage-plan.ps1 and test-signing-plan.ps1. |
| External devices | The sibling 42EDK II distribution has ps4gbe, ps4sdio, ps4wdi, ps4wlan, ps4gpu and ps4hda INFs, install scripts, SDIO checks and Windows setup helpers. These are separate packages. No bus, StorPort, SATA, NVMe, USB miniport, PEP, WDF project, ASL or ACPI override is tracked in Liverpool. No NCQ, sector reporting, IOMMU or firmware edits here. |

Use native/SOURCES.md for the pinned upstream revisions, hashes, prerequisites and bootstrap instructions. Build tools include Python 3.12, LLVM/MinGW clang-cl and lld, WDK/SDK headers 10.0.26100.0, MSVC 2022 x64, SDK and WDK tools 10.0.22621.0, Framework 4.8 csc, and optional CMake 3.31.6. Preserve the release DLLs and their licenses. The launcher does not contain AMD Software.

## Defect triage

Severity reflects potential impact. Measurements below are host fixtures. No console frame-rate increase has been established.

| Severity | Driver | File / symbol | Root cause | Expected gain |
|---|---|---|---|---|
| Critical, open | Both WDDM targets | liverpool.c / LiverpoolSetPowerState | Full-table path assumes engines retain power. No proven restore after a real rail loss or surprise removal. | Avoid hangs and stale DMA on resume once verified. Current changes only report requested power and suppress stale samples. |
| High, mitigated | Pro SDMA | gladius_sdma.h / GlMove, GlSubmit | Two synchronous submissions even for separate boxes. Polling up to 5 ms per fence with 2 microsecond stalls. | One copy and fence instead of two for 8 tested disjoint cases. Overlap still stages. Timeout cost and physical quiescence remain open. |
| High, mitigated | Display-only | display.c / QueueRect, CopyRect | Four-slot batch repeatedly evicted the final slot. Partial edge overlap caused duplicate writes. | Rotating 8-slot stack batch. 16 repeated inputs required 8 copies. Overlapping fixture wrote 84 of 108 input bytes. No extra VRAM reads. |
| High, guarded | All | display.c / DisplayMapFramebuffer | Pitch multiplication and signed coordinate conversion needed explicit limits. | Reject oversized, zero or misaligned geometry before mapping. Preserve WC with UC fallback. |
| High, open | WDDM | liverpool_wddm.c / LiverpoolFlipTo, wddm.c / Present | No console evidence for changed timings, overlay planes, cursor or flip latency. | Keep existing 1080p path. Need fence-to-vblank traces before widening support. |
| Medium, fixed | WDDM | wddm.c / Bc250WddmPresent | Timestamp every call and periodically format a log message. | One successful-DDI counter increment. No periodic timing or log in this wrapper. |
| Medium, mitigated | Panel | Gpu.cpp / Sample | Allocated wildcard PDH result buffer and queried its size on every sample. | Reuse capacity, resize on demand, stop unnecessary minimized polling. |
| Medium, open | WDDM | Both ps4gpu.inf router sections | Legacy machine-wide AppRouter and DesktopRouter entries. | InfVerif 1304 remains twice per WDDM INF. Changing registry scope needs matching router migration. |

## Memory, signals and power

1. Firmware creates the active display. Windows supplies translated resources and DxgkCbAcquirePostDisplayOwnership. The panel validates ACPI signatures and checksums and validates PS4F microcode descriptors separately. It never interprets a firmware HOB as a Windows pointer. Missing POST fields can be filled only from the checked active GOP surface with compatible supplied fields. Ps4CheckFramebuffer rejects overlap with Windows RAM. Preserve the firmware mode and map pixels WC, falling back to UC. BAR5 registers stay UC. No new WB alias, raw physical-memory interface or user-selected address is added.
2. Stage 0 uses the final source image, clips every region, preserves holes and row padding and bounds pending work on the stack. Only the one-boot Pro 2D experiment can send prebuilt SDMA0 packets. The original fence and failure path remain. Overlapping moves use scratch, disjoint moves use the existing rectangular copy with both pitches validated. A timed-out operation disables that experiment. A real timeout still needs DMA-stop verification on a Pro.
3. Full WDDM keeps command submission and paging separate from the display DDIs. The original Liverpool flip code requires a valid aligned card address and an unlocked firmware surface. LiverpoolFlipToFirmware runs before WDDM and engine teardown. Windows graphics owns interrupt connection and scheduling. Preserve the translated MSI checks and the existing IH/ISR/DPC completion path. A returned DDI or adapter count cannot prove the display latched the frame. No additional IoConnectInterruptEx, bus-master DMA adapter, scatter/gather list, ISR or DPC has been introduced.
4. The metrics owner follows the existing single-adapter guard. Start resets atomics. Stop unregisters its ETW provider before engine release. The query copies a fixed-size snapshot, holds no device reference after return and issues no MMIO. A D-state request clears cached temperature. Full WDDM still relies on retention. Stage 0 shuts the test engine down when leaving D0. No new clock, fan, P-state, TDR or reset policy.
5. The advertised Liverpool and Gladius maxima are nominal values in liverpool_caps.c and native/render.py (800/1375 and 911/1700 MHz GPU/memory). They are never substituted for live samples. perf_data.c exposes 85/95 °C as driver metadata. These are not measured silicon trip points. Reference fan levels from Ps4ConfigLib.c are 0, 15, 40, 70 and 100 at 50, 60, 70, 75 and 80 °C. Ps4FanLib.c converts levels into controller thresholds. The panel displays that reference only. Firmware remains in charge.

## Read-only ABI v1

Use native/ps4gpu_ioctl.h on both sides. Send IOCTL_PS4GPU_QUERY (0x83346000) as the inner opcode of D3DKMTEscape, D3DKMT_ESCAPE_DRIVERPRIVATE, zero flags, no device or context. Bc250Escape routes the PS4 adapter to Ps4Query. There is no public DeviceIoControl endpoint or bus driver. No tuning command is exposed. The snapshot is a 64-byte, packed, little-endian input/output buffer. Initialize all bytes to zero, then set Code, Version = 1 and Bytes = 64. Query at approximately 1 Hz. Discard invalid replies and check the PCI ID against the opened adapter.

| Byte offset | Field |
|---|---|
| 0, 4, 8, 12 | Four uint32 words for code, version, length and reserved zero |
| 16, 20, 24, 28 | Caps, PCI device in high word with vendor in low word, DEVICE_POWER_STATE and IRQ type (0 unknown, 1 line, 2 message) |
| 32, 36, 40, 44 | POST width, height, pitch in bytes, last adapter temperature in tenths °C. Expires after 5 seconds. |
| 48, 56 | uint64 successful adapter present DDIs and reported VRAM capacity in bytes |

Caps bits 0 through 6 respectively indicate present count, power, full WDDM, WC, cached temperature, VRAM capacity and assigned interrupt. Use KMT adapter/node performance data and PDH for optional clocks, 3D use and dedicated memory usage. Flip latency is unavailable. Errors include STATUS_INFO_LENGTH_MISMATCH, STATUS_REVISION_MISMATCH, STATUS_INVALID_PARAMETER, STATUS_DEVICE_NOT_READY and STATUS_NOT_SUPPORTED. No new mandatory registry keys or changed hardware IDs. Older panels and stage scripts have pinned versions. Use the matching kit.

## Verification on hardware

- Establish recovery first. Keep the prior working INF, firmware version, Windows image and a known-good boot route. Capture the unmodified serial boot log. Use only a debugger transport verified on the particular board. Save matching PDBs from build/family, build/pro and build/pro3d.
- Test one PCI ID at a time. Capture dxdiag /t before and after, System logs, System > Save report, and resource assignments. Check POST pitch, PS4F, reserved VRAM, Test Mode, MSI and actual WDDM start. Verify display-only for two minutes before optional tests. Follow ACCELERATION.md for the two-restart Stage 8 sequence.
- Record D3D feature levels and the two-frame shader result. Run the same workload at the same resolution, with matching sync and caps, cold and warm cache. Compare CPU time, bandwidth, frame percentiles and visual corruption against v0.6. Log DPC/ISR tails using LatencyMon or WPR/WPA during idle, scrolling, game load and USB/storage activity. Check fence completion before dependent work and compare to hardware vblank. Never infer FPS from the kernel count.
- On an isolated test system, run the panel and compact monitor together. Toggle HUD and CSV, refresh, close, restart, disable/re-enable the adapter and inspect stale handles, CPU, pool and ETW loss. Exercise stop and restart before D3 tests. Monitor HDMI, inhibit additional submissions on failure and recover via Stage 0. Avoid sleep on a machine you rely on until real D3 retention is proven.
- Capture lifecycle events using an elevated test terminal. Run logman start LiverpoolKmd -p "{a02d38cd-31e1-4786-959b-d4857b61e476}" 1 4 -o Liverpool.etl -ets and logman stop LiverpoolKmd -ets after a controlled restart of the display device. No ETW collection service is installed. For a bugcheck, retain the dump locally, load the matching symbols in WinDbg, run !analyze -v, kv and lmvm ps4gpu or lmvm ps4dod. Include the bugcheck code and failing module in the issue. Redact personal data and never post full dumps or firmware.

## Open hardware gates

- TODO(HW-VERIFY) Compare phase4/gpu.c, Ps4DisplayDxe/Dce8.c and liverpool_wddm.c against read-only, timestamped before/after scanout, flip latch, interrupt and fence traces on each model. Need evidence of supported cursor/plane formats, FIFO limits, timing, link and rollback before exposing custom resolutions or scaling. No 15-second revert is necessary until there is a mode setter.
- TODO(HW-VERIFY) Capture SDMA ring pointers, fence writeback and idle status through timeout and D0/D3. Establish MMIO availability after removal before any new reset or interrupt-driven wait. Hardware references are in native/SOURCES.md and the existing Gladius headers.
- TODO(HW-VERIFY) Check 42EDK II Ps4HvDxe/HvFan.c, Ps4FanLib.c, Ps4ConfigLib.c and the firmware sensor path against independent temperature and tachometer readings. Verify ownership, thermal limits and automatic recovery before accepting writes. No guessed controller packets, offsets or frequency tables.
- TODO(HW-VERIFY) Storage and southbridge work requires the actual storage/bus driver project, ACPI resource trace, DMA masks, negotiated queue depth, sector sizes and IRQ topology. The external driver bundle alone cannot establish that contract.
