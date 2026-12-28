"""Expose cumulative counters through ABI 2. No additional GPU reads in Escape."""


def apply(name,code,replace,display_only):
    if name=='liverpool.c':
        return replace(code,'    Ps4ProbeBegin();', '''    RtlZeroMemory(&Ps4Stats,sizeof(Ps4Stats));
    Ps4ProbeBegin();''')
    if name=='display.c':
        on_skip='GlUnsafe() ? STATUS_IO_TIMEOUT : STATUS_SUCCESS' if display_only else 'STATUS_SUCCESS'
        return replace(code,'    CopyUpdates(device, Present);', '''    if (!CopyUpdates(device, Present)) return '''+on_skip+''';
    // The DOD DDI has a single writer. Publish once per frame, never per row.
    InterlockedExchange64(&Ps4Stats.DamageRects,Ps4DisplayStats.Regions);
    InterlockedExchange64(&Ps4Stats.CopyRects,Ps4DisplayStats.Copies);
    InterlockedExchange64(&Ps4Stats.CopyBytes,Ps4DisplayStats.Bytes);''')
    if display_only: return code
    if name=='liverpool_hw.c':
        code=replace(code,'extern void Ps4FrameSignal(void);','#include "ps4_counters.h"\nextern void Ps4FrameSignal(void);')
        code=replace(code,'        if (InterlockedExchange(&hw->IhVUpdate, 0) != 0) WddmLiverpoolVBlank(Device);','''        const ULONG updates = (ULONG)InterlockedExchange(&hw->IhVUpdate, 0);
        if (updates) {
            InterlockedAdd64(&Ps4Stats.VBlank,updates);
            WddmLiverpoolVBlank(Device);
        }''')
    if name=='liverpool_wddm.c':
        code=replace(code,'#include "ps4_fence.h"','#include "ps4gpu_ioctl.h"\n#include "ps4_fence.h"')
        code=replace(code,'    // cik_sdma_set_trap_irq_state: the TRAP', '''    InterlockedExchange(&Ps4Stats.EngineCaps,hw->SdmaRunning ?
        PS4_DIAG_SDMA | (hw->CopyOnSdma ? PS4_DIAG_TRAP_WAIT : 0) : 0);
    // cik_sdma_set_trap_irq_state: the TRAP''')
        code=replace(code,'        InterlockedIncrement(&g_FrameCopyWinCount);','''        InterlockedIncrement64(&Ps4Stats.CopyBatches);
        InterlockedIncrement(&g_FrameCopyWinCount);''')
        code=replace(code,'        InterlockedExchange(&g_FrameCopyClosed, 1);','''        InterlockedOr(&Ps4Stats.EngineCaps,PS4_DIAG_COPY_CLOSED);
        InterlockedExchange(&g_FrameCopyClosed, 1);''')
        code=replace(code,'        InterlockedIncrement(&g_LvpFlipCount);', '''        InterlockedIncrement64(&Ps4Stats.PageFlips);
        InterlockedIncrement(&g_LvpFlipCount);''')
        code=replace(code,'    InterlockedIncrement(&hw->PagingJobs);','''    InterlockedIncrement64(&Ps4Stats.PagingSubmits);
    InterlockedIncrement(&hw->PagingJobs);''')
        code=replace(code,'    if (InterlockedIncrement(&hw->Node0SdmaJobs)', '''    InterlockedIncrement64(&Ps4Stats.SdmaSubmits);
    if (InterlockedIncrement(&hw->Node0SdmaJobs)''')
        code=replace(code,'    if (InterlockedIncrement(&hw->Node0Jobs)', '''    InterlockedIncrement64(&Ps4Stats.GfxSubmits);
    if (InterlockedIncrement(&hw->Node0Jobs)''')
    if name=='wddm.c':
        code=replace(code,'        InterlockedIncrement(&g_LvpTimerTicks);','''        InterlockedIncrement64(&Ps4Stats.TimerTicks);
        InterlockedIncrement(&g_LvpTimerTicks);''')
        code=replace(code,'                    goto blitStats;', '''                    if (acceleratedRows) InterlockedIncrement64(&Ps4Stats.SdmaBlits);
                    goto blitStats;''')
        code=replace(code,'    if (Device->Liverpool) LiverpoolAdapterRestarted(Device, Wddm->AdapterRestarts);', '''    if (Device->Liverpool) InterlockedIncrement64(&Ps4Stats.Recoveries);
    if (Device->Liverpool) LiverpoolAdapterRestarted(Device, Wddm->AdapterRestarts);''')
        code=replace(code,'        for (y = top; y < bottom; y++)\n        {\n            // Use the selected target', '''        if (device->Liverpool) InterlockedIncrement64(&Ps4Stats.CpuBlits);
        for (y = top; y < bottom; y++)
        {
            // Use the selected target''')
        code=code.replace('InterlockedIncrement(&g_LvpFlipCopySkips);','InterlockedIncrement64(&Ps4Stats.FlipSkips); InterlockedIncrement(&g_LvpFlipCopySkips);')
    return code
