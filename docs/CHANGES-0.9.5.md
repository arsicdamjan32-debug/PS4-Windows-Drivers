# Liverpool 0.9.5 development change record

This local update remains unpublished and has no physical PS4 acceptance. The reported Pro power-off and the supplied Slim recovered display resets remain open. See [VALIDATION-0.9.5.md](VALIDATION-0.9.5.md) for the incident context and hardware checklist.

## Changes users can inspect

- Startup confirmation propagates persistent registry failures and preserves failed-attempt guard counts through an orderly stop.
- Existing GFX halt operations precede shared WDDM fence release. Hardware halt completion still requires a console trace.
- Current failed-startup guidance takes priority over advice to run graphics tests.
- Installation details are selectable and scrollable.
- Pro display-only 2D test actions reject overlapping requests and ignore completion after the panel closes.
- Advisors provides Runtime details with known graphics override names, presence and child handling. Raw values remain hidden. Reports include the same bounded summary.
- The read-only startup collector provides a bounded UTC shutdown and recovery timeline. Its CMD launcher prints a unique report path.
- Driver-removal and stage launchers check the administrator token, wait for elevation and preserve child exit codes. Stage input is validated before elevation.
- Canonical driver-removal sources are tracked under native. An ambiguous or localized PnPUtil inventory stops removal before any changes.
- Packaging includes current helper sources, matching pins, verification records and separate x64/x86 private Vulkan loaders. No Windows-wide runtime is installed.

## Model and API boundaries

| Model | PCI IDs | Local driver versions | Physical result |
|---|---|---|---|
| Original PS4 | 1002:9920, 1002:9922 | ps4gpu 1.0.16.0 | Unverified |
| Slim | 1002:9923 | ps4gpu 1.0.16.0 | Supplied upstream 1.0.2.0 resets remain unresolved |
| Pro display | 1002:9924 | ps4dod 1.0.0.14 | Unverified |
| Pro optional WDDM | 1002:9924 | ps4gpu 1.1.0.11 | Reported physical power-off remains unresolved |

Stage 0 remains the installation default. Optional Stage 8 requires verified firmware, model checks and the existing guarded request flow. The new code adds no IOCTL, firmware command, register write, fan write, voltage change or CPU clock target. The INF changes update version and date.

The packaged Mesa, DXVK and vkd3d-proton engines retain their pinned 0.9.0 kit bytes. OpenGL, Vulkan and Direct3D availability still depends on the console, firmware, process architecture and successful hardware tests. x86 Direct3D 12 is unavailable. Forced OpenGL version strings cannot validate API support. Fan curves are read-only previews, and custom scaling, sharpening, enhanced sync and custom display modes remain disabled. CPU controls apply process scheduling or a confirmed temporary existing Windows power plan. They cannot force 2.1 GHz.

## Verification record

Build and package checks are recorded in [the validation record](VALIDATION-0.9.5.md). Host fixtures use simulated devices, registry state, MMIO and harmless child processes. They cannot establish actual GPU execution or a measured performance gain.

The native driver build targets all three kernel variants. Driver signability checks retain four existing InfVerif warning 1304 messages for legacy router HKLM entries in the two WDDM INFs. No WHQL certification or Microsoft production signature is claimed.

## Files changed from published 0.9.4

The following source inventory includes generated INF, patch and payload-manifest updates. Build outputs and local logs are excluded.

<!-- FILE-INVENTORY -->

- `ACCELERATION.md`
- `ENGINEERING.md`
- `Gladius/9924/Render/ps4gpu.inf`
- `Gladius/9924/ps4dod.inf`
- `INSTALL.md`
- `Liverpool.proj`
- `PS4-PRO.md`
- `README.md`
- `docs/CHANGES-0.9.5.md`
- `docs/VALIDATION-0.9.5.md`
- `native/SOURCES.md`
- `native/collect-startup.cmd`
- `native/collect-startup.ps1`
- `native/family.patch`
- `native/family.py`
- `native/gladius.patch`
- `native/gladius3d.patch`
- `native/kit.py`
- `native/lifecycle.py`
- `native/package-diagnostics.py`
- `native/pro-kit.py`
- `native/render.py`
- `native/stage.py`
- `native/test-collect-power-events.ps1`
- `native/test-node0.c`
- `native/test-node0.py`
- `native/test-stage-launcher.ps1`
- `native/test-stage-plan.ps1`
- `native/test-stage-record.c`
- `native/test-stage-record.py`
- `native/test-teardown.c`
- `native/test-teardown.py`
- `native/test-umd.cmd`
- `native/test-uninstall-plan.ps1`
- `native/uninstall.cmd`
- `native/uninstall.ps1`
- `ps4gpu/ps4gpu.inf`
- `ps4gpu/set-stage.cmd`
- `ps4gpu/set-stage.ps1`
- `setup/Liverpool.iss`
- `setup/README.md`
- `setup/build.py`
- `setup/test-installer.ps1`
- `setup/test-payload.py`
- `src/Advisors.cs`
- `src/Checks.cs`
- `src/ConsoleDevice.cs`
- `src/CopyActionChecks.cs`
- `src/Driver.cs`
- `src/DriverProgress.cs`
- `src/GraphicsEnvironment.cs`
- `src/GraphicsEnvironmentChecks.cs`
- `src/OpenGL.cs`
- `src/Panel.cs`
- `src/SetupProbe.cs`
- `src/Shell.cs`
- `src/Startup.cs`
- `src/payload.sha256`
