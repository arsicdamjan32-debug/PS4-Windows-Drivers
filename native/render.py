"""PS4 Pro x64 WDDM overlay on the common Liverpool code, built in an isolated tree."""
from pathlib import Path
from difflib import unified_diff
from hashlib import sha256
import json, re, shutil


def generate(root, src, folder):
    kmd=src/'driver/kmd'
    changes=[]
    def edit(name,*pairs):
        path=kmd/name
        variant=folder/name
        original=code=(variant if variant.exists() else path).read_text()
        for a,b in pairs:
            if code.count(a)!=1: raise ValueError((name,a))
            code=code.replace(a,b)
        changes.extend(unified_diff(original.splitlines(True),code.splitlines(True),'a/driver/kmd/'+name,'b/driver/kmd/'+name))
        (variant if variant.exists() else path).write_text(code,newline='\n')

    # The Pro package can be installed separately. A display-only start must never
    # turn a missing token or failed durable write into an apparent Stage 8 queue.
    # At first DriverEntry there may be no Data key until StartDevice publishes
    # the candidate. Ask the state owner directly, never infer this from a failed
    # registry read. Existing, imported and damaged generations cannot qualify.
    edit('state_kernel.c',('NTSTATUS DriverStateRawNumber(PCWSTR name,ULONG *value)', '''BOOLEAN Ps4FactoryPending(void)
{
    BOOLEAN fresh;
    if (!Acquire()) return FALSE;
    fresh = FactoryPrepared && Candidate && !HasActive && !Data &&
            AcceptedTransfer.origin == AMDGPU_TRANSFER_FRESH;
    Release();
    return fresh;
}

NTSTATUS DriverStateRawNumber(PCWSTR name,ULONG *value)'''))
    edit('liverpool_hw.c',
        ('static void ReadRequest(', 'static NTSTATUS ReadRequest('),
        ('        (void)ReadValue(key, LVP_VALUE_ARM, Arm);','''        if (NT_SUCCESS(levelStatus) && *Level != 0) {
            levelStatus = ReadValue(key, LVP_VALUE_ARM, Arm);
            if (NT_SUCCESS(levelStatus) && (!*Arm || *Arm > MAXLONG || *Level > LVP_STAGE_FULL_TABLE))
                levelStatus = STATUS_INVALID_PARAMETER;
        }'''),
        ('    if (!NT_SUCCESS(levelStatus)) *Level = 0;', '''    if (!NT_SUCCESS(status)) levelStatus = status;
    if (!NT_SUCCESS(levelStatus)) *Level = *Arm = 0;'''),
        ('             (ULONG)levelStatus);', '             (ULONG)levelStatus);\n    return levelStatus;'),
        ('static BOOLEAN g_EntryFullTable;', '''static BOOLEAN g_EntryFullTable;
static ULONG g_EntryArm;
static NTSTATUS g_RequestStatus;
static ULONG g_PendingArm;
static ULONG g_ValidatedArm;
static BOOLEAN g_EntryClear, g_FactoryPending;
extern BOOLEAN Ps4FactoryPending(void);
#define LVP_PRO_UNCONFIRMED L"UnconfirmedStarts"'''),
        ('    Ps4RecordEngine(Device,g_QueueAttempt ?', '''    if (!NT_SUCCESS(g_RequestStatus)) {
        Ps4RecordEngine(Device,12u,g_RequestStatus);
        return;
    }
    Ps4RecordEngine(Device,g_QueueAttempt ?'''),
        ('''    const BOOLEAN record = NT_SUCCESS(DriverStateRawNumber(LVP_VALUE_TRYING, &recordLevel)) &&
                           NT_SUCCESS(DriverStateRawNumber(LVP_VALUE_TRYING_ARM, &recordArm));
    const BOOLEAN wanted = (BOOLEAN)LvpEntryFullTable(NT_SUCCESS(armStatus), arm, record, recordArm);''', '''    const NTSTATUS levelStatus = DriverStateRawNumber(LVP_VALUE_TRYING, &recordLevel);
    const NTSTATUS tokenStatus = DriverStateRawNumber(LVP_VALUE_TRYING_ARM, &recordArm);
    const BOOLEAN record = NT_SUCCESS(levelStatus) && NT_SUCCESS(tokenStatus);
    // Missing is different from unreadable. Incomplete crash records block activation.
    const BOOLEAN clean = levelStatus == STATUS_OBJECT_NAME_NOT_FOUND && tokenStatus == STATUS_OBJECT_NAME_NOT_FOUND;
    const BOOLEAN wanted = clean && NT_SUCCESS(armStatus) && arm && arm <= MAXLONG;'''),
        ('''    const ULONG unconfirmed = GuardUnconfirmedStartCount();
    g_EntryFullTable = wanted && LVP_FULL_TABLE_BUILT && unconfirmed == 0;''','''    // DriverEntry has a prepared state handle, but OpenData needs StartDevice.
    // Only a confirmed previous desktop may select the full DDI table.
    ULONG unconfirmed = 0;
    const NTSTATUS countStatus = DriverStateRawNumber(LVP_PRO_UNCONFIRMED, &unconfirmed);
    g_FactoryPending = Ps4FactoryPending();
    g_EntryClear = !g_FactoryPending && clean && NT_SUCCESS(countStatus) && unconfirmed == 0 &&
                   (wanted || armStatus == STATUS_OBJECT_NAME_NOT_FOUND);
    g_EntryFullTable = wanted && LVP_FULL_TABLE_BUILT && g_EntryClear;
    if (wanted && !NT_SUCCESS(countStatus))
        GuardLog("gladius: entry: guard count unavailable 0x%08X", (ULONG)countStatus);'''),
        ('wanted ? "full table armed, but not built into this image: display-only table"',
         'wanted ? "full table blocked by guard or build: display-only table"'),
        ('    if (wanted && unconfirmed != 0)','    g_EntryArm = g_EntryFullTable ? arm : 0;\n    if (wanted && unconfirmed != 0)'),
        ('''    if (!NT_SUCCESS(DriverStateOpenData(&key))) return Requested >= LVP_STAGE_FULL_TABLE ? 0 : Requested;
    status = ReadValue(key, LVP_VALUE_FULL_ARM, &armed);
    if (Requested == LVP_STAGE_FULL_TABLE && (!NT_SUCCESS(status) || armed != Arm)) {
        g_QueueAttempt = TRUE;
        status = WriteValue(key, LVP_VALUE_FULL_ARM, Arm);
        if (NT_SUCCESS(status)) status = ZwFlushKey(key);
        g_QueueStatus = status;''', '''    status = DriverStateOpenData(&key);
    if (!NT_SUCCESS(status)) {
        g_QueueAttempt = Requested == LVP_STAGE_FULL_TABLE;
        g_QueueStatus = status;
        return 0;
    }
    status = ReadValue(key, LVP_VALUE_FULL_ARM, &armed);
    if (Requested == LVP_STAGE_FULL_TABLE) {
        ULONG guard = 0;
        BOOLEAN wrote = FALSE;
        g_QueueAttempt = TRUE;
        // Only the kernel publishes the next table. A failed read must not replace a guard.
        if (!Arm || Arm > MAXLONG) status = STATUS_INVALID_PARAMETER;
        else if (NT_SUCCESS(status) && armed != Arm) status = STATUS_INVALID_DEVICE_STATE;
        else if (NT_SUCCESS(status) || status == STATUS_OBJECT_NAME_NOT_FOUND) {
            NTSTATUS trying = ReadValue(key,LVP_VALUE_TRYING,&guard);
            NTSTATUS token = ReadValue(key,LVP_VALUE_TRYING_ARM,&guard);
            if (trying != STATUS_OBJECT_NAME_NOT_FOUND || token != STATUS_OBJECT_NAME_NOT_FOUND)
                status = STATUS_INVALID_DEVICE_STATE;
            else if (!NT_SUCCESS(status)) {
                status = WriteValue(key,LVP_VALUE_FULL_ARM,Arm);
                wrote = NT_SUCCESS(status);
            }
        }
        if (NT_SUCCESS(status)) status = ZwFlushKey(key);
        if (NT_SUCCESS(status)) status = ReadValue(key,LVP_VALUE_FULL_ARM,&armed);
        if (NT_SUCCESS(status) && armed != Arm) status = STATUS_DATA_ERROR;
        if (!NT_SUCCESS(status) && wrote) {
            DeleteValue(key,LVP_VALUE_FULL_ARM);
            (void)ZwFlushKey(key);
        }
        g_QueueStatus = status;'''),
        ('level 8 requested: full table armed for the next driver load','level 8 request: queue result'),
        ('''    // A full-table load must bring the engines up whatever is requested now (the table cannot fall back to stage 0),
    // and the request is followed for the next load: a level below 8 disarms the table there.
    if (g_EntryFullTable) {
        if (requested != LVP_STAGE_FULL_TABLE) {
            (void)FullTableFollow(requested, arm);
            GuardLog("liverpool: stage: full table loaded but level %lu requested: engines up for this load, the next "
                     "load is display-only", requested);
        }
        requested = LVP_STAGE_FULL_TABLE;
    } else requested = FullTableFollow(requested, arm);''','''    // Keep Stage 8 private until the read-only probe and durable start count succeed.
    if (!g_EntryFullTable && requested == LVP_STAGE_FULL_TABLE) {
        g_PendingArm = arm;
        requested = 0;
    } else if (!g_EntryFullTable) requested = FullTableFollow(requested, arm);'''),
        ('    return Requested >= LVP_STAGE_FULL_TABLE ? 0 : Requested;\n}', '''    return Requested >= LVP_STAGE_FULL_TABLE ? 0 : Requested;
}

// Only a newly activated, untouched factory generation can start without
// a prior desktop. This can *only* permit the display-only preflight. It
// never changes the DDI table or writes the request on behalf of a user.
static BOOLEAN Ps4ConsumeFactoryStart(void)
{
    ULONG value;
    if (!g_FactoryPending) return FALSE;
    g_FactoryPending = FALSE;
    return !g_EntryFullTable &&
           DriverStateRawNumber(LVP_VALUE_FULL_ARM, &value) == STATUS_OBJECT_NAME_NOT_FOUND &&
           DriverStateRawNumber(LVP_VALUE_TRYING, &value) == STATUS_OBJECT_NAME_NOT_FOUND &&
           DriverStateRawNumber(LVP_VALUE_TRYING_ARM, &value) == STATUS_OBJECT_NAME_NOT_FOUND &&
           DriverStateRawNumber(LVP_PRO_UNCONFIRMED, &value) == STATUS_OBJECT_NAME_NOT_FOUND;
}

void Ps4CancelQueue(NTSTATUS Reason)
{
    g_PendingArm = g_ValidatedArm = 0;
    g_RequestStatus = Reason;
}

// A rejected preflight must leave the inherited desktop usable. Report the
// exact failing check without programming the GPU or changing the request.
void Ps4FinishQueue(BC250_DEVICE* Device, PHYSICAL_ADDRESS Bar, ULONG Bytes,
                    BOOLEAN Message, BOOLEAN Surface, BOOLEAN Timing)
{
    ULONG starts = 0, level = 0, token = 0;
    const ULONG pending = g_PendingArm;
    NTSTATUS status;
    if (!pending) return;
    g_PendingArm = 0;
    status = DriverStateRawNumber(LVP_PRO_UNCONFIRMED, &starts);
    if (NT_SUCCESS(status) && (!g_EntryClear || starts != 1)) status = STATUS_INVALID_DEVICE_STATE;
    if (NT_SUCCESS(status)) status = ReadRequest(Device, &level, &token);
    if (NT_SUCCESS(status) && (level != LVP_STAGE_FULL_TABLE || token != pending)) status = STATUS_INVALID_DEVICE_STATE;
    if (!NT_SUCCESS(status)) Ps4RecordEngine(Device,12,status);
    else if (!Bar.QuadPart || Bytes < LVP_MMIO_MIN_BYTES) Ps4RecordEngine(Device,10,STATUS_DEVICE_CONFIGURATION_ERROR);
    else if (!Message) Ps4RecordEngine(Device,13,STATUS_DEVICE_CONFIGURATION_ERROR);
    else if (!Surface) Ps4RecordEngine(Device,14,STATUS_DEVICE_CONFIGURATION_ERROR);
    else if (!Timing) Ps4RecordEngine(Device,11,STATUS_GRAPHICS_INVALID_FREQUENCY);
    else {
        // A successful probe cannot establish that the desktop is stable.
        // Hold only a volatile token until the driver's one-shot confirmation.
        g_ValidatedArm = pending;
        Ps4RecordEngine(Device,9,STATUS_PENDING);
    }
}

// Called exactly once at PASSIVE_LEVEL, after the existing 60/120 s present
// guard. Re-read both the driver key and durable guard before publishing.
void Ps4ConfirmQueue(BC250_DEVICE* Device, NTSTATUS Confirmation)
{
    ULONG level = 0, token = 0, starts = 0;
    const ULONG pending = g_ValidatedArm;
    NTSTATUS status = Confirmation;
    if (!pending) return;
    g_ValidatedArm = 0;
    if (NT_SUCCESS(status)) status = DriverStateRawNumber(LVP_PRO_UNCONFIRMED, &starts);
    if (NT_SUCCESS(status) && starts != 0) status = STATUS_INVALID_DEVICE_STATE;
    if (NT_SUCCESS(status)) status = ReadRequest(Device, &level, &token);
    if (NT_SUCCESS(status) && (level != LVP_STAGE_FULL_TABLE || token != pending))
        status = STATUS_INVALID_DEVICE_STATE;
    if (!NT_SUCCESS(status)) {
        Ps4RecordEngine(Device,12,status);
        return;
    }
    (void)FullTableFollow(level, token);
    Ps4ReportQueue(Device);
}'''),
        ('    ReadRequest(Device, &requested, &arm);','''    g_PendingArm = g_ValidatedArm = 0;
    // DriverStateActivateDevice has completed. Check the new generation
    // before GuardCheckAndCountStart creates its first durable count.
    if (g_FactoryPending) g_EntryClear = Ps4ConsumeFactoryStart();
    g_RequestStatus = ReadRequest(Device, &requested, &arm);
    if (!NT_SUCCESS(g_RequestStatus)) return;
    // The DDI table is frozen at DriverEntry. Never bring up engines for a stale token.
    if (g_EntryFullTable && (requested != LVP_STAGE_FULL_TABLE || arm != g_EntryArm)) {
        g_RequestStatus = STATUS_INVALID_DEVICE_STATE;
        return;
    }'''))
    edit('liverpool.c',
         ('extern void Ps4ReportQueue(BC250_DEVICE*);','''extern void Ps4ReportQueue(BC250_DEVICE*);
extern void Ps4CancelQueue(NTSTATUS);
extern void Ps4ConfirmQueue(BC250_DEVICE*, NTSTATUS);
extern void Ps4FinishQueue(BC250_DEVICE*, PHYSICAL_ADDRESS, ULONG, BOOLEAN, BOOLEAN, BOOLEAN);'''),
         ('        Ps4RecordStart(Device, NT_SUCCESS(confirmed) ? Ps4Presented : Ps4GuardFailed, confirmed);',
          '''        Ps4ConfirmQueue(Device, confirmed);
        Ps4RecordStart(Device, NT_SUCCESS(confirmed) ? Ps4Presented : Ps4GuardFailed, confirmed);'''),
         ('        GuardStage(StageRefusedByGuard);','''        Ps4CancelQueue(status);
        GuardStage(StageRefusedByGuard);'''),
         ('    Ps4ReportQueue(Device);','''    Ps4ReportQueue(Device);
    if (LiverpoolFullTable() && (!Device->LiverpoolHw || !((LVP_HW*)Device->LiverpoolHw)->Level)) {
        status = STATUS_INVALID_DEVICE_STATE;
        goto failed;
    }'''))
    # Every object must use the same LVP_HW layout, including the ring and reset paths.
    edit('liverpool_regs.h',('LVP_MAX_SHADER_ENGINES                          2','LVP_MAX_SHADER_ENGINES                          4'),
         ('LVP_RASTER_CONFIG_1                             0x00000000u','LVP_RASTER_CONFIG_1                             0x0000002Eu'))
    edit('liverpool.c',('!Ps4Liverpool(Device->PciId)','Device->PciId != 0x99241002u'),
         ('unexpected device, expected Fat or Slim','expected PS4 Pro 1002:9924'),
         ('    LiverpoolStageRun(Device, bar, barBytes, message);','''    // Never start a Pro engine on a guessed framebuffer or line interrupt.
    const BOOLEAN surfaceOk = scanout.Width && Ps4CompatiblePost(Device->Post.PhysicAddress.QuadPart,
        Device->Post.Width, Device->Post.Height, Device->Post.Pitch, scanout.Pitch);
    Ps4FinishQueue(Device, bar, barBytes, message, surfaceOk,
                   (BOOLEAN)Ps4FullTiming(Device->Post.Width, Device->Post.Height, g_CrtcHTotal, g_CrtcVTotal));
    if (message && surfaceOk) {
        LiverpoolStageRun(Device, bar, barBytes, message);
    } else if (Device->LiverpoolHw && ((LVP_HW*)Device->LiverpoolHw)->Level) {
        Ps4RecordEngine(Device,1,STATUS_DEVICE_CONFIGURATION_ERROR);
        if (LiverpoolFullTable()) { status = STATUS_DEVICE_CONFIGURATION_ERROR; goto failed; }
    } else if (LiverpoolFullTable()) {
        status = STATUS_DEVICE_CONFIGURATION_ERROR;
        goto failed;
    }'''))
    edit('liverpool_ucode.c',('!Ps4Liverpool(Hw->Device->PciId)','Hw->Device->PciId != 0x99241002u'))
    edit('liverpool_constants.c',('2 SE, 1 SH','4 SE, 1 SH'),('256 B, 2 SE.', '256 B, 4 SE.'),
         ('0x12011003u','0x12012003u'),
         ('    if (rbPipes == 2 * LVP_MAX_SHADER_ENGINES) {','''    // Reject harvested RBs and unrecognized CU layouts before configuring the CP.
    if (!Ps4ProTopology(Hw->Gb.RbMask,Hw->Gb.CuMask)) {
        GuardLog("gladius: unsupported RB or CU topology");
        return STATUS_DEVICE_CONFIGURATION_ERROR;
    }
    if (rbPipes == 2 * LVP_MAX_SHADER_ENGINES) {'''),
         ('#include "liverpool_hw.h"','#include "liverpool_hw.h"\n#include "ps4_model.h"'),
         ('%lu of 4 render','%lu of 8 render'),
         ('    Hw->Gb.Valid = TRUE;', '''    if (Hw->Gb.RasterConfig != LVP_RASTER_CONFIG ||
        LvpRead(Hw,LVP_mmPA_SC_RASTER_CONFIG_1) != LVP_RASTER_CONFIG_1)
        return STATUS_DEVICE_HARDWARE_ERROR;
    Hw->Gb.Valid = TRUE;'''))
    edit('liverpool_caps.c',('!Ps4Liverpool(Device->PciId)','Device->PciId != 0x99241002u'),
         ('d->max_engine_clock = 800000;', 'd->max_engine_clock = 911000;'),
         ('1375000;              // kHz: GDDR5 at 5.5 Gbps','1700000;              // kHz: nominal GDDR5 at 6.8 Gbps'),
         ('d->num_tcc_blocks = 4;', 'd->num_tcc_blocks = 8;'),
         ('''    d->num_cu_per_sh = Popcount(hw->Gb.CuMask[0]) > Popcount(hw->Gb.CuMask[1]) ? Popcount(hw->Gb.CuMask[0])
                                                                               : Popcount(hw->Gb.CuMask[1]);''',
          '    d->num_cu_per_sh = 9;  // Checked on all four engines by Ps4ProTopology.'))
    (root/'native/gladius3d.patch').write_text(''.join(changes),newline='\n')


def package(root,out):
    base=root/'ps4gpu'
    radv=root/'build/mesa-pro/bin64/src/amd/vulkan'
    spec=(base/'ps4gpu.inf').read_text()
    # Only register the x64 ICD built with the Pro topology checks. Keep DWM on the CPU.
    files=['ps4gpu.sys','ps4gpuumd.dll','bc250d3d_router.dll','bc250d3d.dll','amdgpu_wddm_d3d11.dll',
           'amdgpu_wddm_dxvk.dll','amdgpu_wddm_radv_d3d11.dll','amdgpu_wddm_d3d11.config',
           'vulkan_radeon.dll','radeon_icd.x86_64.json','ps4gpu_gl.dll','bc250d3d_radeonsi.dll']
    targets=root/'build/gl7/out64/src/gallium/targets'
    gl={'ps4gpu_gl.dll':targets/'wgl/ps4gpu_gl.dll','bc250d3d_radeonsi.dll':targets/'d3d10umd/bc250d3d_radeonsi.dll'}
    lines=[]
    for s in spec.splitlines():
        if s.startswith(';') or s.startswith(('Name9920','Name9922','%Name9920','%Name9922')): continue
        if s.startswith('HKR,, ') and 'Wow,' in s: continue
        if re.match(r'^[\w.]+\.(dll|sys|config|json)\b',s) and s.split()[0] not in files:continue
        s=s.replace('9923','9924').replace('Liverpool Slim CUH-2xxx','Gladius Pro CUH-7xxx (3D test)')
        s=s.replace('1.0.12.0','1.1.0.7').replace('DwmForceCpu, 0x00010001, 0','DwmForceCpu, 0x00010001, 1')
        s=s.replace(r', %13%\amdgpu_wddm_d3d12.dll','')
        if s.startswith('HKLM,') and ', Allow,' in s:continue
        lines.append(s)
    (out/'ps4gpu.inf').write_bytes(('\r\n'.join(lines)+'\r\n').encode('ascii'))
    for f in files[1:]:
        if f in ('vulkan_radeon.dll','amdgpu_wddm_radv_d3d11.dll'):
            shutil.copy2(radv/'vulkan_radeon.dll',out/f)
        elif f in gl:shutil.copy2(gl[f],out/f)
        elif f.endswith('.json'):
            manifest=json.loads((radv/f).read_text())
            manifest['ICD']['library_path']=r'.\vulkan_radeon.dll'
            (out/f).write_text(json.dumps(manifest,indent=4))
        elif f.endswith('.config'):
            cfg=(base/f).read_bytes()
            def digest(name):return sha256((base/name).read_bytes()).digest()
            if len(cfg)!=132 or cfg[68:]!=digest(files[5])+digest(files[6]):raise ValueError('Unexpected DXVK engine manifest')
            (out/f).write_bytes(cfg[:100]+sha256((out/files[6]).read_bytes()).digest())
        else:shutil.copy2(base/f,out/f)
