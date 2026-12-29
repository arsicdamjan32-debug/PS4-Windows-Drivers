"""Single fail-closed activation policy for every Liverpool and Gladius WDDM miniport."""


def harden(name,code):
    def edit(unit,*pairs):
        nonlocal code
        if unit!=name: return
        for a,b in pairs:
            if code.count(a)!=1: raise ValueError((unit,a))
            code=code.replace(a,b)

    edit('guard.c',
         ('''NTSTATUS GuardConfirmStartDurable(void)
{
    HANDLE key;
    NTSTATUS status=OpenParameters(&key);
    if (!NT_SUCCESS(status)) return status;
    status=WriteDword(key,L"UnconfirmedStarts",0);
    if (NT_SUCCESS(status)) status=ZwFlushKey(key);
    ZwClose(key);
    GuardLog("guard: healthy start confirmation persistence 0x%08X",status);
    if (NT_SUCCESS(status)) GuardStartConfirmed();
    return status;
}''', '''void Ps4RetainStartCount(void)
{
    // A prior start may have confirmed this boot. This attempt failed its
    // own confirmation, so its count must survive an orderly stop as well.
    // Consume only this attempt's eligibility to return a count.
    g_StartCounted = FALSE;
    GuardLog("guard: failed confirmation retains this start count through orderly stop");
}

NTSTATUS GuardConfirmStartDurable(void)
{
    HANDLE key;
    ULONG previous = 0, stored = 0;
    NTSTATUS status = DriverStateRawNumber(L"UnconfirmedStarts", &previous);

    if (!NT_SUCCESS(status)) { Ps4RetainStartCount(); return status; }
    status = OpenParameters(&key);
    if (NT_SUCCESS(status)) {
        status = WriteDword(key,L"UnconfirmedStarts",0);
        if (NT_SUCCESS(status)) status = ZwFlushKey(key);
        ZwClose(key);
    }
    if (NT_SUCCESS(status)) status = DriverStateRawNumber(L"UnconfirmedStarts", &stored);
    if (NT_SUCCESS(status) && stored != 0) status = STATUS_DATA_ERROR;
    GuardLog("guard: healthy start confirmation persistence 0x%08X",status);
    if (NT_SUCCESS(status)) {
        GuardStartConfirmed();
    } else {
        Ps4RetainStartCount();
        // A failed write or flush may have already stored zero. The stage
        // record has been cleared, so restore the count before returning.
        // A guard-only repeat may have started at zero. A failed repeat
        // conservatively leaves one unconfirmed start.
        const ULONG held = previous ? previous : 1;
        NTSTATUS restore = GuardStoreSetting(L"UnconfirmedStarts", held);
        if (NT_SUCCESS(restore)) restore = DriverStateRawNumber(L"UnconfirmedStarts", &stored);
        if (NT_SUCCESS(restore) && stored != held) restore = STATUS_DATA_ERROR;
        if (NT_SUCCESS(restore))
            GuardLog("guard: guard count restored to %lu after confirmation failure", held);
        else
            GuardLog("guard: confirmation failed 0x%08X, guard restore failed 0x%08X, persistence uncertain",
                     (ULONG)status, (ULONG)restore);
    }
    return status;
}'''))

    # A display-only start must never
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
static BOOLEAN g_HoldRecord;
extern BOOLEAN Ps4FactoryPending(void);
#define LVP_PS4_UNCONFIRMED L"UnconfirmedStarts"
#include "ps4_recovery.h"'''),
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
    const NTSTATUS countStatus = DriverStateRawNumber(LVP_PS4_UNCONFIRMED, &unconfirmed);
    g_FactoryPending = Ps4FactoryPending();
    g_EntryClear = !g_FactoryPending && clean && NT_SUCCESS(countStatus) && unconfirmed == 0 &&
                   (wanted || armStatus == STATUS_OBJECT_NAME_NOT_FOUND);
    g_EntryFullTable = wanted && LVP_FULL_TABLE_BUILT && g_EntryClear;
    if (wanted && !NT_SUCCESS(countStatus))
        GuardLog("liverpool: entry: guard count unavailable 0x%08X", (ULONG)countStatus);'''),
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
        // A reset or a different request can win while ZwFlushKey sleeps.
        // Never remove a value that has changed or is no longer readable.
        if (!NT_SUCCESS(status) && wrote &&
            NT_SUCCESS(ReadValue(key,LVP_VALUE_FULL_ARM,&armed)) && armed == Arm) {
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
           DriverStateRawNumber(LVP_PS4_UNCONFIRMED, &value) == STATUS_OBJECT_NAME_NOT_FOUND;
}

void Ps4CancelQueue(NTSTATUS Reason)
{
    g_PendingArm = g_ValidatedArm = 0;
    g_RecoverArm = g_RecoverLevel = 0;
    g_FirstDisplay = g_FirstChecked = FALSE;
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
    ULONG problem = 12;
    if (!pending && !g_FirstDisplay) return;
    g_PendingArm = 0;
    status = DriverStateRawNumber(LVP_PS4_UNCONFIRMED, &starts);
    if (NT_SUCCESS(status) && (!g_EntryClear || starts != 1)) status = STATUS_INVALID_DEVICE_STATE;
    if (pending && NT_SUCCESS(status)) {
        status = ReadRequest(Device, &level, &token);
        if (NT_SUCCESS(status) && (level != LVP_STAGE_FULL_TABLE || token != pending)) status = STATUS_INVALID_DEVICE_STATE;
    }
    if (NT_SUCCESS(status)) {
        if (!Bar.QuadPart || Bytes < LVP_MMIO_MIN_BYTES) { problem = 10; status = STATUS_DEVICE_CONFIGURATION_ERROR; }
        else if (!Message) { problem = 13; status = STATUS_DEVICE_CONFIGURATION_ERROR; }
        else if (!Surface) { problem = 14; status = STATUS_DEVICE_CONFIGURATION_ERROR; }
        else if (!Timing) { problem = 11; status = STATUS_GRAPHICS_INVALID_FREQUENCY; }
    }
    if (g_FirstDisplay && !pending) {
        // PnP can start the display *before* the installer can publish the
        // requested level. Save only a volatile preflight for that first boot.
        g_FirstDisplay = FALSE;
        g_FirstChecked = TRUE;
        g_FirstResult = status;
        g_FirstProblem = problem;
        return;
    }
    if (!NT_SUCCESS(status)) Ps4RecordEngine(Device,problem,status);
    else {
        // A successful probe cannot establish that the desktop is stable.
        // Hold only a volatile token until the driver's one-shot confirmation.
        g_ValidatedArm = pending;
        Ps4RecordEngine(Device,9,STATUS_PENDING);
    }
}

// Called exactly once at PASSIVE_LEVEL, after the visible desktop present
// guard. Re-read both the driver key and durable guard before publishing.
void Ps4ConfirmQueue(BC250_DEVICE* Device, NTSTATUS Confirmation)
{
    ULONG level = 0, token = 0, starts = 0;
    const BOOLEAN first = g_FirstChecked;
    ULONG pending = g_ValidatedArm;
    NTSTATUS status = Confirmation;
    if (!NT_SUCCESS(status)) g_HoldRecord = TRUE;
    g_ValidatedArm = 0;
    if (g_RecoverArm) {
        ULONG arm = g_RecoverArm;
        g_RecoverArm = 0;
        if (NT_SUCCESS(status)) status = Ps4RetireAttempt(Device, g_RecoverLevel, arm);
        Ps4RecordEngine(Device,15,status);
        return;
    }
    if (g_FirstChecked && !pending) {
        g_FirstChecked = FALSE;
        if (!NT_SUCCESS(status)) return;
        status = ReadRequest(Device, &level, &token);
        if (!NT_SUCCESS(status) || level != LVP_STAGE_FULL_TABLE || !Ps4StageReceipt(Device, level, token)) return;
        if (!NT_SUCCESS(g_FirstResult)) { Ps4RecordEngine(Device,g_FirstProblem,g_FirstResult); return; }
        pending = token;
    }
    if (!pending) return;
    if (NT_SUCCESS(status)) status = DriverStateRawNumber(LVP_PS4_UNCONFIRMED, &starts);
    if (NT_SUCCESS(status) && starts != 0) status = STATUS_INVALID_DEVICE_STATE;
    if (NT_SUCCESS(status)) status = ReadRequest(Device, &level, &token);
    if (NT_SUCCESS(status) && (level != LVP_STAGE_FULL_TABLE || token != pending))
        status = STATUS_INVALID_DEVICE_STATE;
    if (!NT_SUCCESS(status)) {
        Ps4RecordEngine(Device,12,status);
        return;
    }
    (void)FullTableFollow(level, token);
    // The installer or an explicit reset can race the flush. Never report a
    // queue for a request that changed. Remove only our own publication.
    if (NT_SUCCESS(g_QueueStatus)) {
        HANDLE key;
        ULONG published;
        status = ReadRequest(Device, &level, &token);
        if (NT_SUCCESS(status) && (level != LVP_STAGE_FULL_TABLE || token != pending ||
            (first && !Ps4StageReceipt(Device, level, token)))) status = STATUS_INVALID_DEVICE_STATE;
        if (!NT_SUCCESS(status)) {
            g_QueueStatus = status;
            if (NT_SUCCESS(DriverStateOpenData(&key))) {
                if (NT_SUCCESS(ReadValue(key, LVP_VALUE_FULL_ARM, &published)) && published == pending) {
                    DeleteValue(key, LVP_VALUE_FULL_ARM);
                    (void)ZwFlushKey(key);
                }
                ZwClose(key);
            }
        }
    }
    Ps4ReportQueue(Device);
}'''),
        ('    ReadRequest(Device, &requested, &arm);','''    g_PendingArm = g_ValidatedArm = 0;
    // DriverStateActivateDevice has completed. Check the new generation
    // before GuardCheckAndCountStart creates its first durable count.
    g_HoldRecord = g_FirstDisplay = g_FirstChecked = FALSE;
    g_RecoverArm = g_RecoverLevel = 0;
    if (g_FactoryPending) {
        g_EntryClear = Ps4ConsumeFactoryStart();
        g_FirstDisplay = g_EntryClear;
    }
    g_RequestStatus = ReadRequest(Device, &requested, &arm);
    if (!NT_SUCCESS(g_RequestStatus) || requested != 0) g_FirstDisplay = FALSE;
    if (!NT_SUCCESS(g_RequestStatus)) return;
    if (!g_EntryFullTable && !requested) Ps4CaptureRecovery(Device);
    // Diagnostic Levels 1..7 may not replace a held or incomplete crash record either.
    if (!g_EntryFullTable && requested && requested < LVP_STAGE_FULL_TABLE && !g_EntryClear) {
        g_RequestStatus = STATUS_INVALID_DEVICE_STATE;
        return;
    }
    // The DDI table is frozen at DriverEntry. Never bring up engines for a stale token.
    if (g_EntryFullTable && (requested != LVP_STAGE_FULL_TABLE || arm != g_EntryArm)) {
        g_RequestStatus = STATUS_INVALID_DEVICE_STATE;
        return;
    }'''))
    edit('liverpool_hw.c',
         ('''static void RecordClear(void)
{
    HANDLE key;
    NTSTATUS status = DriverStateOpenData(&key);

    if (!NT_SUCCESS(status)) return;
    DeleteValue(key, LVP_VALUE_TRYING);
    DeleteValue(key, LVP_VALUE_TRYING_ARM);
    (void)ZwFlushKey(key);
    ZwClose(key);
}''', '''static NTSTATUS RecordClear(void)
{
    HANDLE key;
    UNICODE_STRING name;
    ULONG unused;
    NTSTATUS status = DriverStateOpenData(&key);

    if (!NT_SUCCESS(status)) return status;
    RtlInitUnicodeString(&name, LVP_VALUE_TRYING);
    status = ZwDeleteValueKey(key, &name);
    if (NT_SUCCESS(status)) {
        RtlInitUnicodeString(&name, LVP_VALUE_TRYING_ARM);
        status = ZwDeleteValueKey(key, &name);
    }
    if (NT_SUCCESS(status)) status = ZwFlushKey(key);
    if (NT_SUCCESS(status)) {
        const NTSTATUS level = ReadValue(key, LVP_VALUE_TRYING, &unused);
        const NTSTATUS token = ReadValue(key, LVP_VALUE_TRYING_ARM, &unused);
        if (level != STATUS_OBJECT_NAME_NOT_FOUND) status = NT_SUCCESS(level) ? STATUS_DATA_ERROR : level;
        else if (token != STATUS_OBJECT_NAME_NOT_FOUND) status = NT_SUCCESS(token) ? STATUS_DATA_ERROR : token;
    }
    ZwClose(key);
    return status;
}'''),
         ('if (Hw->Recorded && !Hw->Confirmed) RecordClear();',
          'if (!g_HoldRecord && Hw->Recorded && !Hw->Confirmed) (void)RecordClear();'),
         ('''void LiverpoolStageConfirm(_Inout_ BC250_DEVICE* Device)
{
    LVP_HW* hw = (LVP_HW*)Device->LiverpoolHw;

    if (hw == NULL || !hw->Recorded || hw->Confirmed) return;
    RecordClear();
    hw->Confirmed = TRUE;
    GuardLog("liverpool: stage: level %lu confirmed healthy, crash record cleared", hw->Reached);
}''', '''NTSTATUS Ps4ConfirmStageRecord(_Inout_ BC250_DEVICE* Device)
{
    LVP_HW* hw = (LVP_HW*)Device->LiverpoolHw;
    ULONG unconfirmed = 0;
    NTSTATUS status;

    if (g_HoldRecord) return STATUS_INVALID_DEVICE_STATE;
    if (hw == NULL || !hw->Recorded || hw->Confirmed) return STATUS_SUCCESS;
    // Keep the independently stored guard until every record operation has
    // succeeded. Missing or unreadable count state cannot authorize a clear.
    status = DriverStateRawNumber(LVP_PS4_UNCONFIRMED, &unconfirmed);
    if (NT_SUCCESS(status) && unconfirmed == 0) status = STATUS_INVALID_DEVICE_STATE;
    if (NT_SUCCESS(status)) status = RecordClear();
    if (!NT_SUCCESS(status)) {
        g_HoldRecord = TRUE;
        GuardLog("liverpool: stage: crash record clear failed 0x%08X", (ULONG)status);
        return status;
    }
    return STATUS_SUCCESS;
}

void LiverpoolStageConfirm(_Inout_ BC250_DEVICE* Device)
{
    LVP_HW* hw = (LVP_HW*)Device->LiverpoolHw;
    // The only caller has completed both the record clear and durable guard.
    if (g_HoldRecord || hw == NULL || !hw->Recorded || hw->Confirmed) return;
    hw->Confirmed = TRUE;
    GuardLog("liverpool: stage: level %lu confirmed healthy, crash record cleared", hw->Reached);
}'''),
         ('if (storm != 3) return;', 'if (storm != 3) return;\n        g_HoldRecord = TRUE;'),
         ('GuardLog("liverpool: the adapter reset failed:', 'g_HoldRecord = TRUE;\n    GuardLog("liverpool: the adapter reset failed:'))
    edit('liverpool.c',
         ('extern void Ps4ReportQueue(BC250_DEVICE*);','''extern void Ps4ReportQueue(BC250_DEVICE*);
extern NTSTATUS Ps4ConfirmStageRecord(BC250_DEVICE*);
extern void Ps4RetainStartCount(void);
extern void Ps4CancelQueue(NTSTATUS);
extern void Ps4ConfirmQueue(BC250_DEVICE*, NTSTATUS);
extern void Ps4FinishQueue(BC250_DEVICE*, PHYSICAL_ADDRESS, ULONG, BOOLEAN, BOOLEAN, BOOLEAN);'''),
         ('        NTSTATUS confirmed = GuardConfirmStartDurable();',
          '''        NTSTATUS confirmed = Ps4ConfirmStageRecord(Device);
        if (!NT_SUCCESS(confirmed)) Ps4RetainStartCount();
        else confirmed = GuardConfirmStartDurable();
        if (NT_SUCCESS(confirmed)) LiverpoolStageConfirm(Device);'''),
         ('        Ps4RecordStart(Device, NT_SUCCESS(confirmed) ? Ps4Presented : Ps4GuardFailed, confirmed);',
          '''        Ps4ConfirmQueue(Device, confirmed);
        if (NT_SUCCESS(confirmed)) {
            InteropStartConfirmed(Device);
        }
        Ps4RecordStart(Device, NT_SUCCESS(confirmed) ? Ps4Presented : Ps4GuardFailed, confirmed);'''),
         ('        GuardStage(StageRefusedByGuard);','''        Ps4CancelQueue(status);
        GuardStage(StageRefusedByGuard);'''),
         ('    Ps4ReportQueue(Device);','''    Ps4ReportQueue(Device);
    if (LiverpoolFullTable() && (!Device->LiverpoolHw || !((LVP_HW*)Device->LiverpoolHw)->Level)) {
        status = STATUS_INVALID_DEVICE_STATE;
        goto failed;
    }'''))
    edit('liverpool.c',
         ('    LiverpoolStageConfirm(Device);\n    InteropStartConfirmed(Device);\n',''),
         ('    LiverpoolStageRun(Device, bar, barBytes, message);','''    // Never start an engine on a guessed framebuffer or line interrupt.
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
    return code
