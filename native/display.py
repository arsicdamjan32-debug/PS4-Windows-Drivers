"""Generate isolated display-only sources. Leave the accelerated Slim tree alone."""
from pathlib import Path
from difflib import unified_diff
import re

MODELS={'9920':'Fat CUH-10xx / 11xx','9922':'Fat CUH-12xx','9924':'Pro CUH-7xxx'}

def splice(text,begin,end,replacement):
    i=text.index(begin)
    j=text.index(end,i+len(begin))
    return text[:i]+replacement+text[j:]

def generate(root,src,obj,patch=None):
    # Keep the existing display-only DDI implementation and registry schema. No stage
    # preparation, register probe, firmware fallback, GPU engines or full table.
    folder=obj/'source'
    folder.mkdir(exist_ok=True)
    diff=''
    for name in ['liverpool.c','liverpool_hw.c']:
        rel='driver/kmd/'+name
        original=(src/rel).read_text()
        code=original
        if name=='liverpool.c':
            code=splice(code,'    // Stage 1: what Ps4GpuStage asks','    // The boot-loop guard,','')
            code=splice(code,'        // A refused start would leave','    GuardStage(StageStartGuardPassed);','''        GuardStage(StageRefusedByGuard);
        return status; // let the OS recover instead of repeating a failed display start
    }
''')
            code=splice(code,'    if (Device->PciId != LIVERPOOL_PCI_ID)', '    GuardStartStep(L"AcquirePostDisplayOwnership");','''#if PS4_DOD_ID != 0x9920 && PS4_DOD_ID != 0x9922 && PS4_DOD_ID != 0x9924
#error The framebuffer variant must target one known Fat or Pro GPU
#endif
    if (Device->PciId != ((PS4_DOD_ID << 16u) | 0x1002u)) {
        status = STATUS_NOT_SUPPORTED;
        goto failed;
    }
    // There is no interrupt handler for a level-triggered GPU line in this variant.
    if (ProbeInterrupt(Device, &message) && !message) {
        status = STATUS_DEVICE_CONFIGURATION_ERROR;
        goto failed;
    }

'''.replace('PS4_DOD_ID <<','(ULONG)PS4_DOD_ID <<'))
            code=splice(code,'    // The read-only look at the display engine first:', '    Device->DisplayStart = Bc250DisplayStartClassify','''    // Only the firmware surface handed over by dxgkrnl is usable. Never guess
    // the scan-out address from Slim BAR offsets on a different graphics chip.
    if (!NT_SUCCESS(status)) goto failed;
    if (Device->Post.Width != 1920 || Device->Post.Height != 1080 ||
        Device->Post.Pitch < 1920u * 4u || Device->Post.Pitch > 8192u ||
        (Device->Post.Pitch & 3u) != 0 || Device->Post.PhysicAddress.QuadPart <= 0 ||
        Device->Post.PhysicAddress.QuadPart > MAXLONGLONG - 8192 * 1080) {
        status = STATUS_GRAPHICS_NO_ACTIVE_VIDPN;
        goto failed;
    }
''')
            code=code.replace('    status = probeStatus;\n    if (!NT_SUCCESS(status)) goto failed;','')
            code=splice(code,'    // Stage 1, when asked for:', '    InterlockedExchange(&Device->RetainedPowerPhase, BC250_POWER_ACTIVE);','''    GuardStage(StageStartMmioDone);
''')
            code=splice(code,'    if (Device->FullWddm) {\n        GuardLog("liverpool: started, FULL','    return STATUS_SUCCESS;', '''    GuardLog("PS4 DOD: firmware display only, hardware acceleration disabled");
''')
            code=code.replace('    ULONG pci = 0, bytes = 0, barBytes = 0;\n    PHYSICAL_ADDRESS bar;', '    ULONG pci = 0, bytes = 0;')
            code=code.replace('    DXGK_DISPLAY_INFORMATION scanout;\n    NTSTATUS status, probeStatus;','    NTSTATUS status;')
            code=code.replace('    LiverpoolStagePresented(Device);','').replace('    LiverpoolStageConfirm(Device);','')
            code=code.replace('            found = TRUE;\n            *Message = (d->Flags & CM_RESOURCE_INTERRUPT_MESSAGE) != 0;', '''            found = TRUE;
            *Message = (d->Flags & CM_RESOURCE_INTERRUPT_MESSAGE) != 0;
            if (!*Message) return TRUE;''')
            entry=code.split('NTSTATUS LiverpoolStartDevice(')[1].split('NTSTATUS LiverpoolStopDevice(')[0]
            for symbol in ['LiverpoolProbe(', 'LiverpoolStartFull(', 'LiverpoolStagePrepare(', 'LiverpoolStageRun(', 'GuardResetUnconfirmedStarts(']:
                if symbol in entry: raise ValueError(symbol)
        else:
            code=splice(code,'BOOLEAN LiverpoolEntryFullTable(void)','// A start on either table:', '''BOOLEAN LiverpoolEntryFullTable(void)
{
    // Ignore even a stale registry request from an accelerated installation.
    g_EntryFullTable = FALSE;
    return FALSE;
}

''')
        (folder/name).write_text(code,newline='\n')
        diff+=''.join(unified_diff(original.splitlines(True),code.splitlines(True),'a/'+rel,'b/'+rel))
    (patch or root/'native/display-only.patch').write_text(diff,newline='\n')
    return folder

def make_inf(root,did,folder):
    base=(root.parent/'PS4-Windows-Drivers/ps4gpu/ps4gpu.inf').read_text()
    defaults=base[base.index('[AmdgpuStateDefaults]\n'):base.index('[Strings]')]
    info=base[base.index('[Version]'):base.index('[SourceDisksFiles]')]
    info=info.replace('ps4gpu.cat','ps4dod.cat').replace('12/19/2026,1.0.2.0','12/26/2026,1.0.0.1')
    info+='''[SourceDisksFiles]
ps4dod.sys = 1

[Manufacturer]
%Provider% = Models,NTamd64.10.0...19041

[Models.NTamd64.10.0...19041]
%DeviceName% = Ps4Gpu_Install, PCI\\VEN_1002&DEV_'''+did+'''

[Ps4Gpu_Install]
FeatureScore = F8
CopyFiles = Ps4Gpu_Files

[Ps4Gpu_Files]
ps4dod.sys

'''
    info+=base[base.index('[Ps4Gpu_Install.HW]'):base.index('; Generated by tools/state')].replace('ps4gpu','ps4dod')
    info+=defaults+'''[Strings]
PackageProductVersion = "0.1.0.0"
Provider = "Liverpool Community"
DiskName = "PS4 firmware display driver"
ServiceName = "PS4 firmware display only"
DeviceName = "PS4 '''+MODELS[did]+''' (display only)"
'''
    (folder/'ps4dod.inf').write_bytes(info.replace('\n','\r\n').encode('ascii'))
