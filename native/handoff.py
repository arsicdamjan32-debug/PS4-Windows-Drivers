"""Read-only GOP/CRTC handoff checks shared by the three PS4 miniports."""


def apply(code,replace):
    code=replace(code,'#include "ps4_model.h"','''#include "ps4_model.h"
#include "ps4_probe_kernel.h"''')
    # CM_FULL_RESOURCE_DESCRIPTOR contains a variable-length array. Advancing
    # with List[i] handles only a single populated descriptor. Account for the
    # optional trailing device-specific data before visiting another list.
    code=replace(code,'static BOOLEAN ProbeInterrupt(','''static PCM_FULL_RESOURCE_DESCRIPTOR Ps4NextResource(PCM_PARTIAL_RESOURCE_LIST Partial)
{
    UCHAR* next = (UCHAR*)(Partial->PartialDescriptors + Partial->Count);
    if (Partial->Count) {
        PCM_PARTIAL_RESOURCE_DESCRIPTOR last = &Partial->PartialDescriptors[Partial->Count-1];
        if (last->Type == CmResourceTypeDeviceSpecific) next += last->u.DeviceSpecificData.DataSize;
    }
    return (PCM_FULL_RESOURCE_DESCRIPTOR)next;
}

static BOOLEAN ProbeInterrupt(''')
    before='''    for (i = 0; list != NULL && i < list->Count; i++) {
        PCM_PARTIAL_RESOURCE_LIST partial = &list->List[i].PartialResourceList;'''
    if code.count(before)!=2: raise ValueError('unexpected resource scans')
    code=code.replace(before,'''    PCM_FULL_RESOURCE_DESCRIPTOR full = list ? list->List : NULL;
    for (i = 0; list != NULL && i < list->Count; i++) {
        PCM_PARTIAL_RESOURCE_LIST partial = &full->PartialResourceList;
        if (i+1 < list->Count) full = Ps4NextResource(partial);''')
    code=replace(code,'    *Message = FALSE;\n    PCM_FULL_RESOURCE_DESCRIPTOR',
                      '    *Message = FALSE;\n    Ps4IrqMask = 0;\n    PCM_FULL_RESOURCE_DESCRIPTOR')
    code=replace(code,'            *Message = (d->Flags & CM_RESOURCE_INTERRUPT_MESSAGE) != 0;', '''            const BOOLEAN msi = (d->Flags & CM_RESOURCE_INTERRUPT_MESSAGE) != 0;
            Ps4IrqMask |= msi ? 2u : 1u;
            *Message = Ps4IrqMask == 2u;''')
    code=replace(code,'*Message ? "message" : "line", (ULONG)d->Flags','msi ? "message" : "line", (ULONG)d->Flags')
    code=replace(code,'    *Message = interrupt && message;', '''    *Message = interrupt && message;
    if (*Message) Ps4Probe.Checks |= PS4_PROBE_MSI;
    if (Ps4IrqMask == 3u) Ps4Probe.Checks |= PS4_PROBE_MIXED_IRQ;''')
    code=replace(code,'    if (NT_SUCCESS(status)) *Bar = bar;', '''    Ps4Probe.ProbeStatus = (unsigned)status;
    if (NT_SUCCESS(status)) {
        *Bar = bar;
        Ps4Probe.BarBytes = *BarBytes;
        Ps4Probe.Checks |= PS4_PROBE_BAR;
    }''')
    code=replace(code,'    if (mmio == NULL) {\n        GuardLog("liverpool: probe skipped,',
                 '    if (mmio == NULL) {\n        Ps4Probe.ProbeStatus = (unsigned)STATUS_INSUFFICIENT_RESOURCES;\n        GuardLog("liverpool: probe skipped,')
    code=replace(code,'    if (origin == 0 && Ps4Reservation(location,offset,memMiB) &&', '''    // Existing DCE8 reads only. See Ps4Pkg/Drivers/Ps4DisplayDxe/Dce8.c
    // (Dce8SetPrimarySurface), AtomDisplay.c and phase4/gpu.c:configure_vram.
    Ps4Probe.Checks |= PS4_PROBE_MAPPED;
    Ps4Probe.HTotal = g_CrtcHTotal;
    Ps4Probe.VTotal = g_CrtcVTotal;
    if (pitch && pitch <= 16384u) Ps4Probe.ScanoutPitch = pitch * 4;
    if (!origin) Ps4Probe.Checks |= PS4_PROBE_ORIGIN;
    if (Ps4Reservation(location,offset,memMiB)) {
        Ps4Probe.Checks |= PS4_PROBE_MEMORY;
        Ps4Probe.ReservationMiB = memMiB;
    }
    if (Ps4GopSurface(location,offset,surface,control,pitch,xEnd,yEnd)) Ps4Probe.Checks |= PS4_PROBE_LAYOUT;
    if (Ps4FullTiming(xEnd,yEnd,g_CrtcHTotal,g_CrtcVTotal)) Ps4Probe.Checks |= PS4_PROBE_TIMING;
    if (origin == 0 && Ps4Reservation(location,offset,memMiB) &&''')
    code=replace(code,'        Scanout->Width = xEnd;', '''        Ps4Probe.Checks |= PS4_PROBE_SCANOUT;
        if (Ps4CompatiblePost(Device->Post.PhysicAddress.QuadPart, Device->Post.Width, Device->Post.Height,
                              Device->Post.Pitch, pitch * 4)) Ps4Probe.Checks |= PS4_PROBE_POST;
        Scanout->Width = xEnd;''')
    code=replace(code,'            Device->Post = scanout;', '''            Device->Post = scanout;
            Ps4Probe.Checks |= PS4_PROBE_ADOPTED;''')
    code=replace(code,'    status = DisplayMapFramebuffer(Device);','''    Ps4Probe.Checks |= PS4_PROBE_RAM_CLEAR;
    status = DisplayMapFramebuffer(Device);''')
    code=replace(code,'    GuardStage(StageStartFramebufferMapped);','''    if (Device->FramebufferCacheProtect == PAGE_WRITECOMBINE) Ps4Probe.Checks |= PS4_PROBE_WC;
    GuardStage(StageStartFramebufferMapped);''')
    code=replace(code,'    GuardStage(StageStartEnter);','''    Ps4ProbeBegin();
    g_CrtcHTotal = g_CrtcVTotal = 0;
    GuardStage(StageStartEnter);''')
    code=replace(code,'    Ps4RecordStart(Device, Ps4Failed, status);','''    Ps4ProbePublish(Device,status);
    Ps4RecordStart(Device, Ps4Failed, status);''')
    code=replace(code,'    Ps4RecordStart(Device, Ps4Started, STATUS_SUCCESS);','''    Ps4ProbePublish(Device,STATUS_SUCCESS);
    Ps4RecordStart(Device, Ps4Started, STATUS_SUCCESS);''')
    return code
