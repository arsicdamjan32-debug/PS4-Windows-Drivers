"""Reproducible overlays for the accelerated Liverpool family and the Gladius DOD."""
from pathlib import Path
from difflib import unified_diff
import re,shutil,runpy

models={'9920':'Fat CUH-10xx or 11xx','9922':'Fat CUH-12xx','9923':'Slim CUH-2xxx'}

def replace(code,old,new):
    if code.count(old)!=1: raise ValueError(old)
    return code.replace(old,new)

def generate(root,src,obj,pro):
    folder=obj/'source'
    folder.mkdir(exist_ok=True)
    if pro:
        display=runpy.run_path(str(root/'native/display.py'))
        display['generate'](root,src,obj,obj/'initial.patch')
    changes=''
    counters=runpy.run_path(str(root/'native/counters.py'))
    fences=runpy.run_path(str(root/'native/fences.py'))
    blit=runpy.run_path(str(root/'native/blit.py'))
    lifecycle=runpy.run_path(str(root/'native/lifecycle.py'))
    stage=runpy.run_path(str(root/'native/stage.py'))
    common = ['guard.c','wddm.c','perf_data.c','liverpool_ih.c']
    variants = (['liverpool.c','liverpool_hw.c','display.c','liverpool_ucode.c'] if pro else
                ['state_kernel.c','liverpool.c','liverpool_hw.c','liverpool_wddm.c','liverpool_caps.c',
                 'liverpool_ucode.c','liverpool_gmc.c','display.c','liverpool_paging.c','gfx.c','liverpool_sdma.c'])
    for name in common + variants:
        rel='driver/kmd/'+name
        original=(src/rel).read_text()
        code=(folder/name).read_text() if pro and name in ('liverpool.c','liverpool_hw.c') else original
        if name=='display.c':
            code=replace(code,'#include "bc250kmd.h"','#include "bc250kmd.h"\n#include "ps4_start.h"')
            code=replace(code,'    if (Rect.left >= Rect.right || Rect.top >= Rect.bottom) return;', '''    if (Rect.left >= Rect.right || Rect.top >= Rect.bottom) return;
    if (Ps4DisplayStats.Collect) {
        Ps4DisplayStats.Copies++;
        Ps4DisplayStats.Bytes += (ULONGLONG)(Rect.right-Rect.left)*(Rect.bottom-Rect.top)*4u;
    }''')
            code=replace(code,'    for (y = Rect.top; y < Rect.bottom; y++)','''    // A tightly packed full-width update can use one contiguous write.
    // Partial or padded surfaces must preserve the pitch and untouched pixels.
    if (Rect.left == 0 && (ULONG)Rect.right == Device->Post.Width &&
        Device->Post.Pitch == Device->Post.Width*4u && (ULONG)Present->Pitch == Device->Post.Pitch) {
        SIZE_T start = (SIZE_T)Rect.top * Device->Post.Pitch;
        Ps4CopyPixels((UCHAR*)Device->Framebuffer + start, (const UCHAR*)Present->pSource + start,
                      (SIZE_T)(Rect.bottom-Rect.top) * Device->Post.Pitch,
                      Device->FramebufferCacheProtect == PAGE_WRITECOMBINE);
        return;
    }
    for (y = Rect.top; y < Rect.bottom; y++)''')
            code=replace(code,'    if (!device->PresentSeen) GuardStage(StageFirstPresent);','''    if (!Present->pSource || (ULONG)Present->Pitch < device->Post.Width*4u ||
        (Present->NumMoves && !Present->pMoves) || (Present->NumDirtyRects && !Present->pDirtyRect))
        return STATUS_INVALID_PARAMETER;
    if (!device->PresentSeen) GuardStage(StageFirstPresent);''')
            code=replace(code,'#include "ps4_start.h"','#include "ps4_start.h"'+chr(10)+'#include "ps4_pixels.h"')
            code=replace(code,'RtlCopyMemory(to, from, (SIZE_T)(Rect.right - Rect.left) * 4);',
                         'Ps4CopyPixels(to, from, (SIZE_T)(Rect.right - Rect.left) * 4, Device->FramebufferCacheProtect == PAGE_WRITECOMBINE);')
            # Every rectangle reads the complete new source, including move destinations.
            # Combine consecutive bands only when their union is exactly rectangular.
            first=code.index('    for (i = 0; i < Present->NumMoves; i++) CopyRect')
            last=code.index('    g_Presents++;',first)
            helper='''// Hold at most eight rectangles on the stack. All reads use the final frame,
// so unrelated updates may be reordered, but holes must never be filled.
typedef struct { RECT Rects[8]; ULONG Count, Victim; } PS4_BATCH;
static int MergeRect(RECT* a, RECT b)
{
    if (b.left >= a->left && b.right <= a->right && b.top >= a->top && b.bottom <= a->bottom) return 1;
    if (a->left >= b.left && a->right <= b.right && a->top >= b.top && a->bottom <= b.bottom) {
        *a = b;
        return 1;
    }
    if (a->left == b.left && a->right == b.right && b.top <= a->bottom && b.bottom >= a->top) {
        if (b.top < a->top) a->top = b.top;
        if (b.bottom > a->bottom) a->bottom = b.bottom;
        return 1;
    }
    if (a->top == b.top && a->bottom == b.bottom && b.left <= a->right && b.right >= a->left) {
        if (b.left < a->left) a->left = b.left;
        if (b.right > a->right) a->right = b.right;
        return 1;
    }
    return 0;
}

// Remove a covered edge only when the remainder stays rectangular.
// Containment has already been handled by MergeRect.
static void TrimEdge(RECT* r, RECT cover)
{
    if (cover.left <= r->left && cover.right >= r->right) {
        if (cover.top <= r->top && cover.bottom > r->top) r->top = cover.bottom;
        else if (cover.bottom >= r->bottom && cover.top < r->bottom) r->bottom = cover.top;
    } else if (cover.top <= r->top && cover.bottom >= r->bottom) {
        if (cover.left <= r->left && cover.right > r->left) r->left = cover.right;
        else if (cover.right >= r->right && cover.left < r->right) r->right = cover.left;
    }
}

static void QueueRect(const BC250_DEVICE* Device, const DXGKARG_PRESENT_DISPLAYONLY* Present,
                      PS4_BATCH* Batch, RECT Next)
{
    ULONG i = 0;
    if (Next.left < 0) Next.left = 0;
    if (Next.top < 0) Next.top = 0;
    if (Next.right > (LONG)Device->Post.Width) Next.right = (LONG)Device->Post.Width;
    if (Next.bottom > (LONG)Device->Post.Height) Next.bottom = (LONG)Device->Post.Height;
    if (Next.left >= Next.right || Next.top >= Next.bottom) return;
    while (i < Batch->Count) {
        if (!MergeRect(&Next, Batch->Rects[i])) {
            TrimEdge(&Next, Batch->Rects[i]);
            TrimEdge(&Batch->Rects[i], Next);
            ++i;
            continue;
        }
        // A new strip can bridge two previously separate regions.
        Batch->Rects[i] = Batch->Rects[--Batch->Count];
        i = 0;
    }
    if (Batch->Count == 8) {
        // Rotate evictions so early unrelated updates cannot pin the batch.
        CopyRect(Device, Present, Batch->Rects[Batch->Victim]);
        Batch->Rects[Batch->Victim] = Next;
        Batch->Victim = (Batch->Victim + 1u) & 7u;
        return;
    }
    Batch->Rects[Batch->Count++] = Next;
}

static void FlushRects(const BC250_DEVICE* Device, const DXGKARG_PRESENT_DISPLAYONLY* Present, PS4_BATCH* Batch)
{
    while (Batch->Count) CopyRect(Device, Present, Batch->Rects[--Batch->Count]);
}

'''
            helper+='''// The source is the complete new frame. A full-screen dirty rectangle
// supersedes all move destinations and every other dirty rectangle. Check
// the most recent 16 updates first so the extra work per frame is bounded.
static BOOLEAN CopyVisibleRegions(BC250_DEVICE* device, const DXGKARG_PRESENT_DISPLAYONLY* Present)
{
    ULONG i, count = Present->NumDirtyRects;
    PS4_BATCH pending = {0};
    BOOLEAN moved = FALSE;
    for (i = 0; i < count && i < 16u; ++i) {
        RECT r = Present->pDirtyRect[count-1u-i];
        if (r.left <= 0 && r.top <= 0 && r.right >= (LONG)device->Post.Width &&
            r.bottom >= (LONG)device->Post.Height) {
            CopyRect(device, Present, r);
            return TRUE;
        }
    }
    for (i = 0; i < Present->NumMoves; ++i) QueueRect(device, Present, &pending, Present->pMoves[i].DestRect);
    for (i = 0; i < count; ++i) QueueRect(device, Present, &pending, Present->pDirtyRect[i]);
    // An empty or entirely clipped batch is not evidence of a visible update.
    if (!pending.Count) return moved;
    FlushRects(device, Present, &pending);
    return TRUE;
}

static BOOLEAN CopyUpdates(BC250_DEVICE* device, const DXGKARG_PRESENT_DISPLAYONLY* Present)
{
    if (!CopyVisibleRegions(device, Present)) return FALSE;
    if (Ps4DisplayStats.Collect) {
        Ps4DisplayStats.Frames++;
        Ps4DisplayStats.Regions += (ULONGLONG)Present->NumMoves + Present->NumDirtyRects;
    }
    return TRUE;
}

'''
            code=code[:first]+'    CopyUpdates(device, Present);\n'+code[last:]
            code=replace(code,'    ULONG i;\n\n    if (Present->VidPnSourceId', '\n    if (!device || !Present) return STATUS_INVALID_PARAMETER;\n    if (Present->VidPnSourceId')
            code=replace(code,'NTSTATUS Bc250PresentDisplayOnly(',helper+'NTSTATUS Bc250PresentDisplayOnly(')
        if not pro and name=='liverpool_hw.c':
            # Single-adapter, diagnostic only. Report a queued start only after flushing a new arm.
            code=replace(code,'static BOOLEAN g_EntryFullTable;', '''static BOOLEAN g_EntryFullTable;
static NTSTATUS g_QueueStatus;
static BOOLEAN g_QueueAttempt;
extern void Ps4RecordEngine(BC250_DEVICE*,ULONG,NTSTATUS);
void Ps4ReportQueue(BC250_DEVICE* Device)
{
    Ps4RecordEngine(Device,g_QueueAttempt ? 9u : 0u,g_QueueAttempt ? g_QueueStatus : STATUS_SUCCESS);
}''')
            code=replace(code,'    ReadRequest(Device, &requested, &arm);','''    g_QueueAttempt = FALSE;
    ReadRequest(Device, &requested, &arm);''')
            code=replace(code,'        status = WriteValue(key, LVP_VALUE_FULL_ARM, Arm);','''        g_QueueAttempt = TRUE;
        status = WriteValue(key, LVP_VALUE_FULL_ARM, Arm);''')
            code=replace(code,'        GuardLog("liverpool: stage: level 8 requested:', '''        g_QueueStatus = status;
        GuardLog("liverpool: stage: level 8 requested:''')
            code=replace(code,'    if (Bar.QuadPart == 0 || BarBytes < LVP_MMIO_MIN_BYTES) {','''    Ps4RecordEngine(Device,10,STATUS_PENDING);
    if (Bar.QuadPart == 0 || BarBytes < LVP_MMIO_MIN_BYTES) {
        Ps4RecordEngine(Device,10,STATUS_DEVICE_CONFIGURATION_ERROR);''')
            code=replace(code,'        GuardLog("liverpool: stage: FAIL BAR5 not mapped");','''        Ps4RecordEngine(Device,10,STATUS_INSUFFICIENT_RESOURCES);
        GuardLog("liverpool: stage: FAIL BAR5 not mapped");''')
            code=replace(code,'        status = steps[i].Run(hw);','''        Ps4RecordEngine(Device,steps[i].Level,STATUS_PENDING);
        status = steps[i].Run(hw);''')
            code=replace(code,'        if (!NT_SUCCESS(status)) break;\n        hw->Reached', '''        Ps4RecordEngine(Device,steps[i].Level,status);
        if (!NT_SUCCESS(status)) break;
        hw->Reached''')
        if name=='liverpool_gmc.c':
            code=replace(code,'''    status = LvpDirtyStartReset(Hw);
    if (!NT_SUCCESS(status)) return status;''','''    if (!Ps4Reservation(location,offset,LvpRead(Hw,LVP_mmCONFIG_MEMSIZE))) {
        GuardLog("liverpool: unexpected EDK II VRAM mapping or size");
        return STATUS_DEVICE_CONFIGURATION_ERROR;
    }''')
            start=code.index('    if (RangeIsRam(owned,')
            end=code.index('    // Not a failure',start)
            code=code[:start]+'''    if (RangeIsRam(Hw->VramCpu, Hw->VramBytes)) {
        GuardLog("liverpool: VRAM overlaps Windows memory or the memory map is unavailable");
        return STATUS_CONFLICTING_ADDRESSES;
    }
    if (!NT_SUCCESS(status)) return status;
    // Stage 4 and above need the full, model-matched store. Verify it before reset.
    if (Hw->Level >= 4) {
        if (!Hw->InterruptIsMessage) return STATUS_DEVICE_CONFIGURATION_ERROR;
        status = LvpUcodeLoad(Hw);
        if (!NT_SUCCESS(status)) return status;
    }
    // Only attempt a dirty engine reset after validating the entire reservation.
    status = LvpDirtyStartReset(Hw);
    if (!NT_SUCCESS(status)) return status;
'''+code[end:]
        if name=='liverpool.c':
            code=replace(code,'#include "liverpool_hw.h"','#include "liverpool_hw.h"\n#define PS4_START_IMPLEMENTATION\n#include "ps4_start.h"')
            code=replace(code,'    GuardStartStep(L"AcquirePostDisplayOwnership");','''    Ps4RecordStart(Device, Ps4Starting, STATUS_SUCCESS);
    GuardStartStep(L"AcquirePostDisplayOwnership");''')
            code=replace(code,'    status = DisplayMapFramebuffer(Device);','''    status = Ps4CheckFramebuffer(Device);
    if (!NT_SUCCESS(status)) goto failed;
    status = DisplayMapFramebuffer(Device);''')
            code=replace(code,'    GuardRecordStartStarted();','''    GuardRecordStartStarted();
    Ps4RecordStart(Device, Ps4Started, STATUS_SUCCESS);''')
            code=replace(code,'    GuardRecordStartFailed(status);','''    GuardRecordStartFailed(status);
    Ps4RecordStart(Device, Ps4Failed, status);''')
            code=replace(code,'    wasStarted = Device->Started;', '''    wasStarted = Device->Started;
    if (wasStarted) Ps4RecordStart(Device, Ps4Stopped, STATUS_SUCCESS);''')
            code=replace(code,'''    GuardLog("liverpool: presents for %u s, confirming this start 0x%08X", LIVERPOOL_CONFIRM_SECONDS,
             (ULONG)GuardConfirmStartDurable());''','''    {
        NTSTATUS confirmed = GuardConfirmStartDurable();
        GuardLog("liverpool: start confirmation 0x%08X", (ULONG)confirmed);
        Ps4RecordStart(Device, NT_SUCCESS(confirmed) ? Ps4Presented : Ps4GuardFailed, confirmed);
    }''')
            code=replace(code,'    ULONG location, offset, ihRing','    ULONG origin, memMiB;\n    ULONG location, offset, ihRing')
            code=replace(code,'    ihRing = ProbeRead','''    origin = ProbeRead(mmio,0x1A09u*4u) | ProbeRead(mmio,0x1A0Au*4u) |
             ProbeRead(mmio,0x1A0Bu*4u) | ProbeRead(mmio,0x1A0Cu*4u);
    memMiB = ProbeRead(mmio,0x150Au*4u);
    ihRing = ProbeRead''')
            code=replace(code,'if (LvpScanoutPitch(crtc,', '''if (origin == 0 && Ps4Reservation(location,offset,memMiB) &&
        Ps4GopSurface(location,offset,surface,control,pitch,xEnd,yEnd) &&
        LvpScanoutPitch(crtc,''')
            if pro:
                # The existing DCE8 probe only maps BAR5 read-only. Reject active legacy IRQs,
                # and refuse a line interrupt when its state could not be verified.
                code=replace(code,'    if (ProbeInterrupt(Device, &message) && !message) {\n        status = STATUS_DEVICE_CONFIGURATION_ERROR;\n        goto failed;\n    }','')
                code=replace(code,'    // Only the firmware surface handed over by dxgkrnl is usable. Never guess\n    // the scan-out address from Slim BAR offsets on a different graphics chip.', '''    {
        PHYSICAL_ADDRESS bar;
        BOOLEAN line = ProbeInterrupt(Device, &message) && !message;
        ULONG barBytes;
        DXGK_DISPLAY_INFORMATION scanout;
        NTSTATUS probe;
        if (!NT_SUCCESS(status)) goto failed;
        probe = LiverpoolProbe(Device,&bar,&barBytes,&message,&scanout);
        if (!NT_SUCCESS(probe) || (!scanout.Width && (line || !Device->Post.Width || !Device->Post.Height || !Device->Post.PhysicAddress.QuadPart))) {
            status = STATUS_GRAPHICS_NO_ACTIVE_VIDPN;
            goto failed;
        }
        if (scanout.Width && !Ps4CompatiblePost((ULONGLONG)Device->Post.PhysicAddress.QuadPart,
            Device->Post.Width, Device->Post.Height, Device->Post.Pitch, scanout.Pitch)) {
            status = STATUS_GRAPHICS_NO_ACTIVE_VIDPN;
            goto failed;
        }
        if (scanout.Width && (!Device->Post.Width || !Device->Post.Height ||
            !Device->Post.PhysicAddress.QuadPart || !Device->Post.Pitch)) {
            Device->Post = scanout;
            status = STATUS_SUCCESS;
            GuardLog("gladius: recovered active EDK II scanout from DCE8");
        }
    }''')
                code=replace(code,'#if LIVERPOOL_ALLOW_LINE_IH','#if 0')
                # The optional extra page range contains the two HALT bits read in phase4/gpu.c.
                code=replace(code,'    ULONG origin, memMiB;', '    ULONG origin, memMiB, mapSize, dma0 = MAXULONG, dma1 = MAXULONG;')
                code=replace(code,'    mmio = (const UCHAR*)MmMapIoSpaceEx(bar, LVP_PROBE_BYTES, PAGE_READONLY | PAGE_NOCACHE);','''    mapSize = *BarBytes >= 0xE000u ? 0xE000u : LVP_PROBE_BYTES;
    mmio = (const UCHAR*)MmMapIoSpaceEx(bar, mapSize, PAGE_READONLY | PAGE_NOCACHE);
    if (!mmio && mapSize > LVP_PROBE_BYTES) {
        mapSize = LVP_PROBE_BYTES;
        mmio = (const UCHAR*)MmMapIoSpaceEx(bar, mapSize, PAGE_READONLY | PAGE_NOCACHE);
    }''')
                code=replace(code,'    MmUnmapIoSpace((PVOID)(ULONG_PTR)mmio, LVP_PROBE_BYTES);','''    if (mapSize >= 0xE000u) {
        dma0 = ProbeRead(mmio,0xD048u);
        dma1 = ProbeRead(mmio,0xD848u);
    }
    MmUnmapIoSpace((PVOID)(ULONG_PTR)mmio, mapSize);''')
                code=replace(code,'    if (interrupt && !message &&','    GladiusRecord(Device, location, memMiB, pitch, interrupt, message, Scanout->Width != 0, Ps4Reservation(location,offset,memMiB), dma0, dma1);\n    if (interrupt && !message &&')
                code=replace(code,'#include "bc250kmd.h"','#include "bc250kmd.h"\n#include "gladius_probe.h"')
            else:
                code=replace(code,'    if (Device->Post.Width == 0 || Device->Post.Height == 0 || Device->Post.PhysicAddress.QuadPart == 0) {', '''    if (Device->Post.Width == 0 || Device->Post.Height == 0 || Device->Post.Pitch == 0 || Device->Post.PhysicAddress.QuadPart == 0) {''')
                code=replace(code,'        if (scanout.Width != 0) {','''        if (scanout.Width && NT_SUCCESS(probeStatus) && Ps4CompatiblePost(Device->Post.PhysicAddress.QuadPart,
            Device->Post.Width,Device->Post.Height,Device->Post.Pitch,scanout.Pitch)) {''')
                code=replace(code,'Device->PciId != LIVERPOOL_PCI_ID','!Ps4Liverpool(Device->PciId)')
                code=replace(code,'this image starts 1002:9923 only','unexpected device, expected Fat or Slim')
        if not pro and name=='liverpool.c':
            code=replace(code,'#include "ps4_start.h"','''#include "ps4_start.h"
extern void Ps4ReportQueue(BC250_DEVICE*);
void Ps4RecordEngine(BC250_DEVICE* device,ULONG step,NTSTATUS status)
{
    HANDLE key;
    UNICODE_STRING name;
    LARGE_INTEGER now;
    ULONG data[6]={0x50534701u,device->PciId,step,(ULONG)status,0,0};
    if (KeGetCurrentIrql()!=PASSIVE_LEVEL || !device->PhysicalDeviceObject ||
        !NT_SUCCESS(IoOpenDeviceRegistryKey(device->PhysicalDeviceObject,PLUGPLAY_REGKEY_DRIVER,KEY_SET_VALUE,&key))) return;
    KeQuerySystemTime(&now);
    RtlCopyMemory(data+4,&now,8);
    RtlInitUnicodeString(&name,L"Ps4EngineStart");
    (void)ZwSetValueKey(key,&name,0,REG_BINARY,data,sizeof(data));
    ZwClose(key);
}''')
            code=replace(code,'    Ps4RecordStart(Device, Ps4Starting, STATUS_SUCCESS);','''    Ps4RecordStart(Device, Ps4Starting, STATUS_SUCCESS);
    Ps4ReportQueue(Device);''')
            code=replace(code,'    GuardStartStep(L"LiverpoolStage");','''    GuardStartStep(L"LiverpoolStage");
    // Fail before touching the engines if the full table would reject this scanout.
    if (LiverpoolFullTable() && !Ps4FullTiming(Device->Post.Width, Device->Post.Height,
                                              g_CrtcHTotal, g_CrtcVTotal)) {
        status = STATUS_GRAPHICS_INVALID_FREQUENCY;
        Ps4RecordEngine(Device,11,status);
        goto failed;
    }''')
            code=replace(code,'Device->Post.Width == 1920 && Device->Post.Height == 1080 && g_CrtcHTotal == 2200 && g_CrtcVTotal == 1125',
                         'Ps4FullTiming(Device->Post.Width, Device->Post.Height, g_CrtcHTotal, g_CrtcVTotal)')
            code=replace(code,'        status = LiverpoolStartFull(Device, message);','''        const LVP_HW* ready = (const LVP_HW*)Device->LiverpoolHw;
        // Preserve the failed engine step when the level sequence already unwound.
        BOOLEAN reached = ready && ready->Level && ready->Reached == 7;
        if (reached) Ps4RecordEngine(Device,8,STATUS_PENDING);
        status = LiverpoolStartFull(Device, message);
        if (reached) Ps4RecordEngine(Device,8,status);''')
        if name=='liverpool_wddm.c':
            # The blit DDI and flip worker can enter concurrently. Publishing a ready
            # bit before ExInitializeFastMutex let the second caller use zeroed storage.
            code=replace(code,'''static FAST_MUTEX g_FrameCopyMutex;
static volatile LONG g_FrameCopyMutexReady;
''','')
            code=replace(code,'static volatile LONG g_FrameCopyClosed, g_FrameCopySeq,',
                         'static volatile LONG g_FrameCopySeq,')
            code=replace(code,'NTSTATUS LiverpoolGpuStartup(','''static FAST_MUTEX g_FrameCopyMutex;
static volatile LONG g_FrameCopyClosed;

NTSTATUS LiverpoolGpuStartup(''')
            code=replace(code,'    hw->PagingStarted = TRUE;', '''    // Single adapter. WddmStart publishes Device->Wddm only after this returns.
    ExInitializeFastMutex(&g_FrameCopyMutex);
    // A missing fence closes this start. Only a new, successful paging-node
    // startup may reopen the path. Keep the sequence across restarts.
    InterlockedExchange(&g_FrameCopyClosed, 0);
    hw->PagingStarted = TRUE;''')
            lazy='    if (InterlockedCompareExchange(&g_FrameCopyMutexReady, 1, 0) == 0) ExInitializeFastMutex(&g_FrameCopyMutex);'+chr(10)
            if code.count(lazy)!=2: raise ValueError('Unexpected SDMA frame copy lock sites')
            code=code.replace(lazy,'')
            # Check both GPU address spans before issuing either form of copy.
            # A strided last row must fit the aperture including its last byte.
            code=replace(code,'BOOLEAN LiverpoolFrameCopy(','''static BOOLEAN Ps4CopyRange(const BC250_DEVICE* device, ULONGLONG start, ULONG pitch, ULONG bytes, ULONG rows)
{
    const ULONGLONG base = device->VramMcBase, length = device->VramLength;
    ULONGLONG span;
    if (!bytes || !rows || bytes > pitch || start < base) return FALSE;
    span = (ULONGLONG)(rows - 1) * pitch + bytes;
    return span <= length && start - base <= length - span && start <= ~(ULONGLONG)0 - (span - 1);
}

BOOLEAN LiverpoolFrameCopy(''')
            code=replace(code,'        Bytes > 16u * LVP_FRAME_COPY_CHUNK || KeGetCurrentIrql() != PASSIVE_LEVEL)', '''        !hw->PagingStarted || Bytes > 16u * LVP_FRAME_COPY_CHUNK || KeGetCurrentIrql() != PASSIVE_LEVEL ||
        !Ps4CopyRange(Device,SourceMc,Bytes,Bytes,1) || !Ps4CopyRange(Device,DestinationMc,Bytes,Bytes,1))''')
            code=replace(code,'        RowBytes > LVP_FRAME_COPY_CHUNK || Rows > 16384u || KeGetCurrentIrql() != PASSIVE_LEVEL)', '''        !hw->PagingStarted || RowBytes > LVP_FRAME_COPY_CHUNK || Rows > 16384u || KeGetCurrentIrql() != PASSIVE_LEVEL ||
        !Ps4CopyRange(Device,SourceMc,SourcePitch,RowBytes,Rows) ||
        !Ps4CopyRange(Device,DestinationMc,DestinationPitch,RowBytes,Rows))''')
            # A caller already waiting on the mutex can have passed the outer check
            # just before the previous submission timed out and closed this path.
            code=replace(code,'    // One sub-window packet and one wait', '''    if (g_FrameCopyClosed) {
        ExReleaseFastMutex(&g_FrameCopyMutex);
        return FALSE;
    }
    // One sub-window packet and one wait''')
        if name=='liverpool_caps.c':
            code=replace(code,'    if ((config[0] & 0xFFFFu) != 0x1002u) config[0] = LIVERPOOL_PCI_ID;', '''    // Use the verified enumeration identity, even on a failed subsequent read.
    if (!Ps4Liverpool(Device->PciId)) return STATUS_NOT_SUPPORTED;
    config[0] = Device->PciId;''')
            code=replace(code,'        (void)Device->Dxgk.DxgkCbReadDeviceSpace(Device->Dxgk.DeviceHandle, DXGK_WHICHSPACE_CONFIG, &config[0], 0, 4, &got);\n','')
        if name=='liverpool_ucode.c':
            code=replace(code,'    store = (const PS4F_STORE*)(buf + PS4F_ACPI_HEADER_BYTES);','''    if (!Hw->Device || !Ps4Liverpool(Hw->Device->PciId) || Ps4CheckStore(buf,tableBytes,Hw->Device->PciId)) {
        ExFreePoolWithTag(buf, LVP_TAG);
        return STATUS_INVALID_IMAGE_FORMAT;
    }
    store = (const PS4F_STORE*)(buf + PS4F_ACPI_HEADER_BYTES);''')
            code=replace(code,'    GuardLog("liverpool: ucode: ACPI PS4F unavailable (0x%08X), trying driver directory", (ULONG)status);','''    GuardLog("liverpool: ucode: missing or invalid PS4F (0x%08X)", (ULONG)status);
    return status;''')
        if name not in ['liverpool_hw.c','display.c','state_kernel.c']:code=replace(code,'#include "bc250kmd.h"','#include "bc250kmd.h"\n#include "ps4_model.h"')
        if pro:
            if name=='liverpool_ucode.c':
                code=replace(code,'!Ps4Liverpool(Hw->Device->PciId)','Hw->Device->PciId != 0x99241002u')
            if name=='liverpool_hw.c':
                code=replace(code,'#include "liverpool_hw.h"','#include "liverpool_hw.h"\n#include "gladius_sdma.h"')
                code=replace(code,'    if (hw != NULL && hw->Mmio != NULL) Teardown(hw, TRUE);','    GlQuiesce(Device);\n    if (hw != NULL && hw->Mmio != NULL) Teardown(hw, TRUE);')
            if name=='liverpool.c':
                code=replace(code,'#include "ps4_start.h"','#include "ps4_start.h"\n#define GL_IMPLEMENTATION\n#include "gladius_sdma.h"')
                code=replace(code,'    ULONG pci = 0, bytes = 0;', '''    PHYSICAL_ADDRESS bar;
    ULONG barBytes;
    BOOLEAN verified = FALSE;
    ULONG pci = 0, bytes = 0;''')
                code=replace(code,'        PHYSICAL_ADDRESS bar;\n        BOOLEAN line =','        BOOLEAN line =')
                code=replace(code,'        ULONG barBytes;\n        DXGK_DISPLAY_INFORMATION scanout;', '        DXGK_DISPLAY_INFORMATION scanout;')
                code=replace(code,'        if (scanout.Width && !Ps4CompatiblePost','        verified = scanout.Width && message && !line;\n        if (scanout.Width && !Ps4CompatiblePost')
                code=replace(code,'    GuardStage(StageStartMmioDone);','    GlBegin(Device,bar,barBytes,verified);\n    GuardStage(StageStartMmioDone);')
                code=replace(code,'    InteropStartConfirmed(Device);','    GlConfirmed();\n    InteropStartConfirmed(Device);')
                code=replace(code,'    wasStarted = Device->Started;', '    GlStop(Device);\n    wasStarted = Device->Started;')
                code=replace(code,'    if (DeviceUid == DISPLAY_ADAPTER_HW_ID && State != PowerDeviceD0 && KeGetCurrentIrql() == PASSIVE_LEVEL)\n        LiverpoolStageStop(Device);','''    if (DeviceUid == DISPLAY_ADAPTER_HW_ID && State != PowerDeviceD0) {
        GlStop(Device);
        if (KeGetCurrentIrql() == PASSIVE_LEVEL) LiverpoolStageStop(Device);
    }''')
                code=replace(code,'PS4 DOD: firmware display only, hardware acceleration disabled','PS4 Pro DOD: check GladiusLastCopy for SDMA state')
            if name=='display.c':
                code=replace(code,'#include "ps4_start.h"','#include "ps4_start.h"\n#include "gladius_sdma.h"')
                code=replace(code,'        RtlZeroMemory(device->Framebuffer, device->FramebufferLength); // legacy','        if (!GlBlank(device)) status = STATUS_IO_TIMEOUT; // legacy')
                code=replace(code,'    if (Ps4DisplayStats.Collect) {\n        Ps4DisplayStats.Copies++;', '''    if (GlUnsafe()) return;
    const BOOLEAN filled = GlFill(Device,Present,Rect);
    if (GlUnsafe()) return;
    if (Ps4DisplayStats.Collect) {
        Ps4DisplayStats.Copies++;''')
                code=replace(code,'    // A tightly packed full-width update','    if (filled) return;\n    // A tightly packed full-width update')
                code=replace(code,'    if (!CopyVisibleRegions(device, Present)) return FALSE;',
                    '    if (!GlCanCopy(device) || !CopyVisibleRegions(device, Present) || GlUnsafe()) return FALSE;')
                code=replace(code,'            CopyRect(device, Present, r);','            CopyRect(device, Present, r);\n            GlFullFrame();')
                code=replace(code,'    for (i = 0; i < Present->NumMoves; ++i) QueueRect(device, Present, &pending, Present->pMoves[i].DestRect);','''    moved = GlMove(device,Present);
    if (GlUnsafe()) return FALSE;
    if (moved && Ps4DisplayStats.Collect) {
        const RECT r = Present->pMoves[0].DestRect;
        Ps4DisplayStats.Copies++;
        Ps4DisplayStats.Bytes += (ULONGLONG)(r.right-r.left)*(r.bottom-r.top)*4u;
    }
    if (!moved) {
        for (i = 0; i < Present->NumMoves; ++i) QueueRect(device, Present, &pending, Present->pMoves[i].DestRect);
    }''')
        if name in ('liverpool.c','display.c','wddm.c','perf_data.c'):
            role={'liverpool.c':'#define PS4_METRICS_OWNER','display.c':'#define PS4_METRICS_QUERY'}.get(name,'')
            code=replace(code,'#include "bc250kmd.h"','#include "bc250kmd.h"'+chr(10)+role+chr(10)+'#include "ps4_metrics.h"')
        if name=='liverpool.c':
            code=replace(code,'    Device->Started = TRUE;', """    {
        BOOLEAN m;
        ULONG irq = ProbeInterrupt(Device,&m) ? (m ? 2u : 1u) : 0u;
        Ps4MetricsStart(Device,irq);
    }
    Device->Started = TRUE;""")
            code=replace(code,'    wasStarted = Device->Started;', '    wasStarted = Device->Started;'+chr(10)+'    if (wasStarted) Ps4MetricsStop();')
            code=replace(code,'    // Stage 2: the table', """    if (DeviceUid == DISPLAY_ADAPTER_HW_ID) {
        if (State < PowerDeviceD0 || State > PowerDeviceD3) return STATUS_INVALID_PARAMETER;
        InterlockedExchange(&Ps4Power,State);
        InterlockedExchange64(&Ps4Temp,0);
    }
    // Stage 2: the table""")
        if name=='display.c':
            code=replace(code,'    if (Device->Post.Pitch < Device->Post.Width * 4)',"""    if (!Device->Post.Width || Device->Post.Width > 0x3FFFFFFFu || !Device->Post.Height ||
        Device->Post.Height > 0x7FFFFFFFu || (Device->Post.Pitch & 3u) || Device->Post.Pitch < Device->Post.Width * 4)""")
            code=replace(code,'    if (device->Liverpool) return STATUS_NOT_SUPPORTED;     // every escape is a BC-250 diagnostic or control','    if (device->Liverpool) return Ps4Query(device, Escape);')
            code=replace(code,'    BC250_ESCAPE* data = (BC250_ESCAPE*)Escape->pPrivateDriverData;', '    BC250_ESCAPE* data = Escape ? (BC250_ESCAPE*)Escape->pPrivateDriverData : NULL;')
            code=replace(code,'    Bc250EscapeCommandsUnique();','    if (!device || !Escape) return STATUS_INVALID_PARAMETER;'+chr(10)+'    Bc250EscapeCommandsUnique();')
            code=replace(code,'    g_Presents++;','    InterlockedIncrement64(&Ps4Presents);'+chr(10)+'    g_Presents++;')
        if name=='wddm.c':
            # The one-rectangle fast path previously expanded a cursor-sized
            # update across the full pitch. Use the exact rectangular SDMA path
            # below for a partial row or padded surface.
            code=replace(code,'static void WddmCopyColorRow(','''static BOOLEAN Ps4FullRow(LONG left, LONG right, LONG targetLeft, LONG targetRight,
                          ULONG width, ULONG sourceWidth, ULONG pitch)
{
    return width && width <= sourceWidth && width * 4ull == pitch &&
           left == 0 && right == (LONG)width && targetLeft == 0 && targetRight == (LONG)width;
}

static void WddmCopyColorRow(''')
            # A flip being enabled does not mean a flip has reached the display.
            # Match the whole-frame mirror policy while still scanning the GOP.
            code=replace(code,'            const BOOLEAN mirror = destinationPrimary && !device->VidPnFlipEnabled;',
                         '            const BOOLEAN mirror = mirrorPost;')
            code=replace(code,'        // Liverpool: the rectangle on SDMA1,', '''        const BOOLEAN mirrorPost = destinationPrimary &&
            (device->Liverpool && device->FullWddm ? LiverpoolFlipScanned() == 0 : !device->VidPnFlipEnabled);
        // Liverpool: the rectangle on SDMA1,''')
            code=replace(code,'            if (destinationPrimary && !device->VidPnFlipEnabled &&',
                         '            if (mirrorPost &&')
            code=replace(code,'                cpuPhysical - (ULONGLONG)device->VramPhysical.QuadPart <= device->VramLength - d->Size)',
                         '''                d->Size <= device->VramLength &&
                cpuPhysical - (ULONGLONG)device->VramPhysical.QuadPart <= device->VramLength - d->Size)''')
            # DcnSurfaceBytes already validated both pitches and full extents.
            # A packed frame is contiguous. Padding must remain untouched.
            code=replace(code,"""    for (row=0;row<Height;row++)
        RtlCopyMemory((UCHAR*)Destination+(SIZE_T)row*DestinationPitch,""", """    if (DestinationPitch==SourcePitch && SourcePitch==(SIZE_T)Width*4) {
        RtlCopyMemory(Destination,Source,(SIZE_T)srcBytes);
        return TRUE;
    }
    for (row=0;row<Height;row++)
        RtlCopyMemory((UCHAR*)Destination+(SIZE_T)row*DestinationPitch,""")
            # Exchange R/B in pairs for naturally aligned ABGR scanout rows.
            # Single and odd trailing pixels still use one whole-pixel store.
            code=replace(code,'    if (!SwapRB) { RtlCopyMemory(Dst, Src, Bytes); return; }',"""    if (!SwapRB) { RtlCopyMemory(Dst, Src, Bytes); return; }
    // An incomplete source pixel has no valid B/G/R/A layout. Never touch it.
    Bytes &= ~(SIZE_T)3;
    if (!(((SIZE_T)Dst | (SIZE_T)Src) & 7u)) {
        const ULONGLONG red = 0x000000ff000000ffull;
        while (Bytes >= 8) {
            const ULONGLONG pair = *(const ULONGLONG*)Src;
            *(volatile ULONGLONG*)Dst = (pair & 0xff00ff00ff00ff00ull) |
                                        ((pair & red) << 16) | ((pair >> 16) & red);
            Dst += 8; Src += 8; Bytes -= 8;
        }
    }
    if (!(((SIZE_T)Dst | (SIZE_T)Src | Bytes) & 3u)) {
        for (i=0; i<Bytes; i+=4) {
            ULONG color = *(const ULONG*)(Src+i);
            *(volatile ULONG*)(Dst+i) = (color & 0xff00ff00u) | ((color & 255u)<<16) | ((color>>16)&255u);
        }
        return;
    }""")
            start=code.index('    static volatile LONG calls;',code.index('static NTSTATUS Bc250WddmPresent(_In_'))
            end=code.index('    return status;',start)
            code=code[:start]+"""    // Aggregate successful DDI calls only. No time reads or periodic GuardLog here.
    NTSTATUS status = Bc250WddmPresentImpl(hContext, pPresent);
    if (status == STATUS_SUCCESS) InterlockedIncrement64(&Ps4Presents);
"""+code[end:]
        if name=='perf_data.c':
            code=replace(code,'        S->LiverpoolThermalLimits = 1;',"""        if (ReadTemperature) InterlockedExchange64(&Ps4Temp,S->TemperatureValid ?
            ((KeQueryInterruptTime()/10000u)<<16) | (ULONG)(S->TemperatureMc/100) : 0);
        S->LiverpoolThermalLimits = 1;""")
        if name=='liverpool.c': code=runpy.run_path(str(root/'native/handoff.py'))['apply'](code,replace)
        code=blit['apply'](name,code,replace,pro)
        if not pro or name=='guard.c':
            code=stage['harden'](name,code)
        if not pro:
            code=fences['apply'](name,code,replace)
        code=counters['apply'](name,code,replace,pro)
        code=lifecycle['apply'](name,code,replace,pro)
        (folder/name).write_text(code,newline='\n')
        changes+=''.join(unified_diff(original.splitlines(True),code.splitlines(True),'a/'+rel,'b/'+rel))
    (root/'native'/('gladius.patch' if pro else 'family.patch')).write_text(changes,newline='\n')
    return folder

def package(root,out,pro):
    engines=runpy.run_path(str(root/'native/render.py'))
    if pro:
        runpy.run_path(str(root/'native/display.py'))['make_inf'](root,'9924',out)
        inf=out/'ps4dod.inf'
        inf.write_bytes(inf.read_bytes().replace(b'1.0.0.1',engines['DOD_VERSION'].encode('ascii')))
        return
    base=root.parent/'PS4-Windows-Drivers/ps4gpu'
    inf=(base/'ps4gpu.inf').read_text()
    inf=replace(inf,'12/19/2026,1.0.2.0','12/29/2026,'+engines['BASE_VERSION'])
    inf=replace(inf,'PCI 1002:9923','Fat and Slim').replace('stages 0 and 1','stages 0 to 8')
    inf='; Liverpool Fat and Slim, Stage 0 by default. Optional full WDDM at Stage 8.\n\n'+inf[inf.index('[Version]'):]
    # Remove the obsolete Zink-era routing comment from the pinned INF.
    first=inf.index(' Zink is not shipped')
    last=inf.index('; D3D12 (fourth entry)',first)
    inf=inf[:first]+"""
; DWM prefers the RadeonSI UMD on Fat and Slim. Applications prefer DXVK with hosted RADV.
; The router can fall back to its CPU UMD when opening a GPU adapter fails.
"""+inf[last:]
    lines=''.join(line+'\n' for line in inf.splitlines() if line.startswith('%DeviceName% ='))
    inf=replace(inf,lines,''.join(lines.replace('9923',did).replace('DeviceName','Name'+did) for did in models))
    inf=replace(inf,'DeviceName  = "AMD Radeon (PS4 Liverpool)"','\n'.join('Name'+did+' = "PS4 Liverpool '+label+'"' for did,label in models.items()))
    (out/'ps4gpu.inf').write_bytes(inf.replace('\n','\r\n').encode('ascii'))
    for name in re.findall(r'^([\w.]+)\s*=',inf.split('[SourceDisksFiles]')[1].split('[Manufacturer]')[0],re.M):
        if name!='ps4gpu.sys':shutil.copy2(base/name,out/name)
    engines['package_engines'](root,out)
    # Preserve the maintained request and removal error handling across rebuilds.
    for name in ['set-stage.ps1','set-stage.cmd']:
        script=root/'ps4gpu'/name
        if not script.is_file(): raise FileNotFoundError(script)
        if script.resolve()!=(out/script.name).resolve(): shutil.copy2(script,out/script.name)
    for name in ['uninstall.ps1','uninstall.cmd']:
        shutil.copy2(root/'native'/name,out/name)
    for f in ['NOTICE.txt','ps4-liverpool.patch']:shutil.copy2(base/f,out/f)
    shutil.copytree(base/'licenses',out/'licenses',dirs_exist_ok=True)
