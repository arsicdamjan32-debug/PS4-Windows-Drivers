// Test extracted confirmation and next-load selection with registry failures and no device access.
#include <stdio.h>
#include <stdint.h>
#include <stdarg.h>
#include <string.h>
#include <wchar.h>

typedef int BOOLEAN;
typedef long NTSTATUS;
typedef unsigned long ULONG;
typedef void* HANDLE;
typedef const wchar_t* PCWSTR;
typedef struct { PCWSTR Buffer; } UNICODE_STRING;
typedef struct { int Recorded, Confirmed; ULONG Reached; } LVP_HW;
typedef struct { void* LiverpoolHw; } BC250_DEVICE;
#define _Inout_
#define TRUE 1
#define FALSE 0
#define MAXLONG 0x7fffffffL
#define STATUS_SUCCESS 0L
#define STATUS_ACCESS_DENIED (-1L)
#define STATUS_OBJECT_NAME_NOT_FOUND (-2L)
#define STATUS_IO_DEVICE_ERROR (-3L)
#define STATUS_DATA_ERROR (-4L)
#define STATUS_INVALID_DEVICE_STATE (-5L)
#define STATUS_DEVICE_CONFIGURATION_ERROR (-6L)
#define NT_SUCCESS(status) ((status) >= 0)
#define LVP_VALUE_TRYING L"Ps4GpuStageTrying"
#define LVP_VALUE_TRYING_ARM L"Ps4GpuStageTryingArm"
#define LVP_VALUE_FULL_ARM L"Ps4GpuFullTableArm"
#define LVP_PS4_UNCONFIRMED L"UnconfirmedStarts"
#define LVP_FULL_TABLE_BUILT 1
#define PASSIVE_LEVEL 0
#define GUARD_BOOT_KEY L"GuardBoot"
#define GUARD_BOOT_CONFIRMED L"Confirmed"
#define BC250_MAX_UNCONFIRMED_STARTS 3u
enum { Ps4Presented = 3, Ps4GuardFailed = 6 };
enum { FaultNone, FaultOpen, FaultDeleteLevel, FaultDeleteToken, FaultFlush, FaultReadLevel,
    FaultReadToken, FaultDeleteNoEffect, FaultGuardOpen, FaultGuardWrite, FaultGuardWriteAfterEffect,
    FaultGuardFlush, FaultGuardReadback, FaultGuardNoEffect, FaultCountRead, FaultCountZero };
enum { RestoreNone, RestoreWrite, RestoreFlush, RestoreRead, RestoreNoEffect };
static BOOLEAN g_EntryFullTable;
#ifndef PS4_DOD_TEST
static BOOLEAN g_HoldRecord, g_EntryClear, g_FactoryPending;
static ULONG g_EntryArm;
static NTSTATUS queueStatus;
#else
static int copyConfirmed;
static void GlConfirmed(void) { ++copyConfirmed; }
#endif
static BOOLEAN g_StartCounted;
static ULONG unconfirmed;
static ULONG bootConfirmed;
static int fault, restoreFault, levelPresent, tokenPresent, restoreCalls, zeroWrites;
static int clearLogs, restoreLogs, uncertainLogs, interopConfirmed, recordedState, guardConfirmed;
static NTSTATUS recordedStatus, restoreStatus;

static NTSTATUS DriverStateOpenData(HANDLE* key) { *key = (void*)1; return fault == FaultOpen ? STATUS_ACCESS_DENIED : STATUS_SUCCESS; }
static NTSTATUS OpenParameters(HANDLE* key) { *key = (void*)2; return fault == FaultGuardOpen ? STATUS_ACCESS_DENIED : STATUS_SUCCESS; }
static void RtlInitUnicodeString(UNICODE_STRING* name, PCWSTR value) { name->Buffer = value; }
static NTSTATUS ZwDeleteValueKey(HANDLE key, UNICODE_STRING* name)
{
    (void)key;
    if (!wcscmp(name->Buffer, LVP_VALUE_TRYING)) {
        if (fault == FaultDeleteLevel) return STATUS_ACCESS_DENIED;
        if (fault != FaultDeleteNoEffect) levelPresent = 0;
    } else {
        if (fault == FaultDeleteToken) return STATUS_ACCESS_DENIED;
        tokenPresent = 0;
    }
    return STATUS_SUCCESS;
}
static NTSTATUS WriteDword(HANDLE key, PCWSTR name, ULONG value)
{
    (void)key;
    if (wcscmp(name, LVP_PS4_UNCONFIRMED)) return STATUS_DATA_ERROR;
    if (fault == FaultGuardWrite) return STATUS_ACCESS_DENIED;
    if (value == 0) ++zeroWrites;
    if (fault != FaultGuardNoEffect) unconfirmed = value;
    return fault == FaultGuardWriteAfterEffect ? STATUS_ACCESS_DENIED : STATUS_SUCCESS;
}
static NTSTATUS ZwFlushKey(HANDLE key)
{
    if ((key == (void*)1 && fault == FaultFlush) ||
        (key == (void*)2 && fault == FaultGuardFlush)) return STATUS_IO_DEVICE_ERROR;
    return STATUS_SUCCESS;
}
static void ZwClose(HANDLE key) { (void)key; }
static NTSTATUS ReadValue(HANDLE key, PCWSTR name, ULONG* value)
{
    (void)key;
    *value = 7;
    if (!wcscmp(name, LVP_VALUE_TRYING)) {
        if (fault == FaultReadLevel) return STATUS_ACCESS_DENIED;
        return levelPresent ? STATUS_SUCCESS : STATUS_OBJECT_NAME_NOT_FOUND;
    }
    if (!wcscmp(name, LVP_VALUE_TRYING_ARM)) {
        if (fault == FaultReadToken) return STATUS_ACCESS_DENIED;
        return tokenPresent ? STATUS_SUCCESS : STATUS_OBJECT_NAME_NOT_FOUND;
    }
    if (!wcscmp(name, LVP_VALUE_FULL_ARM)) return STATUS_SUCCESS;
    *value = (ULONG)unconfirmed;
    return STATUS_SUCCESS;
}
static NTSTATUS DriverStateRawNumber(PCWSTR name, ULONG* value)
{
    if (!wcscmp(name, LVP_PS4_UNCONFIRMED)) {
        if (fault == FaultCountRead || (zeroWrites && fault == FaultGuardReadback && !restoreCalls) ||
            (restoreCalls && restoreFault == RestoreRead)) {
            *value = 0; return STATUS_ACCESS_DENIED;
        }
    }
    return ReadValue(NULL, name, value);
}
static NTSTATUS ReadDword(HANDLE key, PCWSTR name, ULONG* value) { return ReadValue(key, name, value); }
static int KeGetCurrentIrql(void) { return PASSIVE_LEVEL; }
static NTSTATUS GuardVolatileStore(PCWSTR child, PCWSTR name, ULONG value)
{
    if (wcscmp(child, GUARD_BOOT_KEY) || wcscmp(name, GUARD_BOOT_CONFIRMED)) return STATUS_DATA_ERROR;
    bootConfirmed = value; ++guardConfirmed;
    return STATUS_SUCCESS;
}
static NTSTATUS GuardVolatileQuery(PCWSTR child, PCWSTR name, ULONG* value)
{
    if (wcscmp(child, GUARD_BOOT_KEY) || wcscmp(name, GUARD_BOOT_CONFIRMED)) return STATUS_DATA_ERROR;
    *value = bootConfirmed;
    return STATUS_SUCCESS;
}
// GuardStoreSetting writes and flushes the catalog value. A flush error may follow the write.
static NTSTATUS GuardStoreSetting(PCWSTR name, ULONG value)
{
    ++restoreCalls;
    if (wcscmp(name, LVP_PS4_UNCONFIRMED)) return STATUS_DATA_ERROR;
    if (restoreFault == RestoreWrite) return STATUS_ACCESS_DENIED;
    if (restoreFault != RestoreNoEffect) unconfirmed = value;
    return restoreFault == RestoreFlush ? STATUS_IO_DEVICE_ERROR : STATUS_SUCCESS;
}
static BOOLEAN Ps4FactoryPending(void) { return FALSE; }
static void GuardLog(const char* format, ...)
{
    if (strstr(format, "crash record cleared")) ++clearLogs;
    if (strstr(format, "guard count restored")) ++restoreLogs;
    if (strstr(format, "guard restore failed")) {
        va_list args; va_start(args, format);
        (void)va_arg(args, ULONG);
        restoreStatus = (NTSTATUS)va_arg(args, ULONG);
        va_end(args);
        if (strstr(format, "persistence uncertain")) ++uncertainLogs;
    }
}
#ifndef PS4_DOD_TEST
static void Ps4ConfirmQueue(BC250_DEVICE* device, NTSTATUS status)
{
    (void)device; queueStatus = status; if (!NT_SUCCESS(status)) g_HoldRecord = TRUE;
}
#endif
static void InteropStartConfirmed(BC250_DEVICE* device) { (void)device; interopConfirmed = 1; }
static void Ps4RecordStart(BC250_DEVICE* device, int state, NTSTATUS status) { (void)device; recordedState = state; recordedStatus = status; }

#include "stage-record.inc"

static int errors;
#define CHECK(expression, message) do { if (!(expression)) { printf("FAIL fault %d restore %d - %s\n", fault, restoreFault, message); ++errors; } } while (0)
static void reset(int injected, LVP_HW* hw)
{
    fault = injected; restoreFault = RestoreNone; levelPresent = tokenPresent = 1;
    unconfirmed = injected == FaultCountZero ? 0 : 3;
    restoreCalls = zeroWrites = 0;
    restoreLogs = uncertainLogs = guardConfirmed = 0; restoreStatus = STATUS_SUCCESS;
    clearLogs = interopConfirmed = recordedState = 0; recordedStatus = STATUS_SUCCESS;
    g_EntryFullTable = FALSE;
#ifndef PS4_DOD_TEST
    queueStatus = STATUS_DATA_ERROR;
    g_HoldRecord = g_EntryClear = g_FactoryPending = FALSE;
#else
    copyConfirmed = 0;
#endif
    g_StartCounted = TRUE; bootConfirmed = 0;
    hw->Recorded = TRUE; hw->Confirmed = FALSE; hw->Reached = 7;
}
static BOOLEAN next_entry(void)
{
    // Confirmation faults are transient. The next image reads the resulting stored values.
    const int originalFault = fault, originalRestore = restoreFault;
    BOOLEAN full;
    fault = FaultNone; restoreFault = RestoreNone;
    full = LiverpoolEntryFullTable();
    fault = originalFault; restoreFault = originalRestore;
    return full;
}
static void orderly_stop(void)
{
    const int originalFault = fault, originalRestore = restoreFault;
    fault = FaultNone; restoreFault = RestoreNone;
    GuardReleaseStart();
    fault = originalFault; restoreFault = originalRestore;
}
#ifndef PS4_DOD_TEST
int main(void)
{
    const NTSTATUS want[] = { STATUS_SUCCESS, STATUS_ACCESS_DENIED, STATUS_ACCESS_DENIED,
        STATUS_ACCESS_DENIED, STATUS_IO_DEVICE_ERROR, STATUS_ACCESS_DENIED, STATUS_ACCESS_DENIED, STATUS_DATA_ERROR,
        STATUS_ACCESS_DENIED, STATUS_ACCESS_DENIED, STATUS_ACCESS_DENIED, STATUS_IO_DEVICE_ERROR,
        STATUS_ACCESS_DENIED, STATUS_DATA_ERROR, STATUS_ACCESS_DENIED, STATUS_INVALID_DEVICE_STATE };
    LVP_HW hw; BC250_DEVICE device = { &hw };
    for (int injected = FaultNone; injected <= FaultCountZero; ++injected) {
        reset(injected, &hw);
        ObserveConfirmation(&device);
        if (injected == FaultNone) {
            CHECK(hw.Confirmed && clearLogs == 1, "durable clear must confirm the attempt");
            CHECK(guardConfirmed == 1 && unconfirmed == 0, "both durable operations must precede the healthy guard mark");
            CHECK(interopConfirmed && recordedState == Ps4Presented && NT_SUCCESS(recordedStatus), "successful clear must reach the healthy result");
            CHECK(queueStatus == STATUS_SUCCESS, "successful clear must reach queue confirmation");
            CHECK(next_entry(), "successful clear must permit the armed next load");
            CHECK(g_EntryArm == 7, "next load must retain the published arm");
            CHECK(Ps4ConfirmStageRecord(&device) == STATUS_SUCCESS && clearLogs == 1, "a repeated stage confirmation must keep the successful result");
            CHECK(GuardConfirmStartDurable() == STATUS_SUCCESS && unconfirmed == 0, "a repeated guard confirmation must accept a stored zero");
        } else {
            CHECK(!hw.Confirmed && clearLogs == 0, "failed clear must retain the unconfirmed state");
            CHECK(g_HoldRecord && guardConfirmed == 0, "a failed combined confirmation must hold the record and never mark the guard healthy");
            CHECK(!interopConfirmed && recordedState == Ps4GuardFailed && !NT_SUCCESS(recordedStatus), "failed clear must reach the failed result");
            CHECK(recordedStatus == want[injected], "confirmation must preserve the registry failure status");
            CHECK(queueStatus == want[injected], "queue confirmation must receive the registry failure status");
            CHECK(!next_entry(), "every failed confirmation must block the next armed load after transient faults recover");
            CHECK(injected == FaultCountZero || unconfirmed == 3, "failed confirmation must preserve or restore the saved nonzero count");
            CHECK(Ps4ConfirmStageRecord(&device) == STATUS_INVALID_DEVICE_STATE, "a held failure must refuse a later stage confirmation");
        }
    }
    for (int restore = RestoreWrite; restore <= RestoreNoEffect; ++restore) {
        reset(FaultGuardFlush, &hw); restoreFault = restore;
        unconfirmed = 1; bootConfirmed = 1;
        ObserveConfirmation(&device);
        CHECK(recordedStatus == STATUS_IO_DEVICE_ERROR && queueStatus == STATUS_IO_DEVICE_ERROR, "rollback failure must preserve the original confirmation failure");
        CHECK(!hw.Confirmed && !clearLogs && !guardConfirmed && !interopConfirmed && g_HoldRecord, "rollback failure must leave the live start unconfirmed");
        CHECK(restoreCalls == 1 && restoreLogs == 0 && uncertainLogs == 1, "failed rollback must report uncertain persistence separately");
        CHECK(restoreStatus == (restore == RestoreWrite || restore == RestoreRead ? STATUS_ACCESS_DENIED :
              restore == RestoreFlush ? STATUS_IO_DEVICE_ERROR : STATUS_DATA_ERROR), "rollback must retain its own failure status in the diagnostic");
        // A rejected write or a write with no effect leaves no recoverable disk marker.
        // The driver must report this uncertainty without claiming a future-load guarantee.
        orderly_stop();
        CHECK(next_entry() == (restore == RestoreWrite || restore == RestoreNoEffect), "the next image must evaluate the actual state left by the failed rollback");
    }
    for (int injected = FaultOpen; injected <= FaultCountZero; ++injected) {
        reset(injected, &hw);
        // A prior healthy start in this boot leaves a boot-wide confirmation.
        // This attempt owns exactly one count, so a mistaken stop refund erases it.
        unconfirmed = injected == FaultCountZero ? 0 : 1; bootConfirmed = 1;
        ObserveConfirmation(&device);
        orderly_stop();
        CHECK(!next_entry(), "a failed confirmation followed by orderly stop must block the next armed load");
        CHECK(injected == FaultCountZero || unconfirmed == 1, "an earlier healthy boot must not refund this failed attempt on stop");
        CHECK(bootConfirmed == 1 && !guardConfirmed && !hw.Confirmed, "failure must preserve the earlier boot witness without confirming this attempt");
        orderly_stop();
        CHECK(injected == FaultCountZero || unconfirmed == 1, "a repeated stop must retain the failed attempt count");
    }
    reset(FaultNone, &hw); unconfirmed = 1; bootConfirmed = 1;
    orderly_stop();
    CHECK(unconfirmed == 0 && !g_StartCounted, "an ordinary orderly stop in a confirmed boot must still return this attempt count");
    orderly_stop();
    CHECK(unconfirmed == 0, "an ordinary repeated stop must not subtract twice");
    reset(FaultNone, &hw); unconfirmed = 1;
    orderly_stop();
    CHECK(unconfirmed == 1, "a boot with no healthy witness must retain an unconfirmed ordinary stop");
    reset(FaultNone, &hw);
    ObserveConfirmation(&device); orderly_stop();
    CHECK(unconfirmed == 0 && bootConfirmed == 1 && guardConfirmed == 1, "a successfully confirmed start must remain confirmed after stop");
    reset(FaultGuardFlush, &hw); unconfirmed = 0;
    CHECK(GuardConfirmStartDurable() == STATUS_IO_DEVICE_ERROR && unconfirmed == 1 && restoreCalls == 1,
          "guard-only failure after a prior zero must restore a conservative nonzero count");
    CHECK(!next_entry(), "the conservative count must block the next load");
    reset(FaultNone, &hw); device.LiverpoolHw = NULL;
    ObserveConfirmation(&device);
    CHECK(interopConfirmed && recordedState == Ps4Presented, "display-only preflight has no engine record to clear");
    CHECK(guardConfirmed == 1 && unconfirmed == 0, "display-only confirmation must still persist the guard result");
    if (errors) return 1;
    puts("stage record, guard rollback and next-load failure checks passed");
    return 0;
}
#else
int main(void)
{
    const NTSTATUS want[] = { STATUS_ACCESS_DENIED, STATUS_ACCESS_DENIED, STATUS_ACCESS_DENIED,
        STATUS_IO_DEVICE_ERROR, STATUS_ACCESS_DENIED, STATUS_DATA_ERROR, STATUS_ACCESS_DENIED };
    LVP_HW hw; BC250_DEVICE device = { &hw };
    for (int injected = FaultGuardOpen; injected <= FaultCountRead; ++injected) {
        reset(FaultNone, &hw); unconfirmed = 0;
        CHECK(GuardCheckAndCountStart(TRUE) == STATUS_SUCCESS && unconfirmed == 1 && g_StartCounted,
              "Pro display start must own one durably counted attempt");
        fault = injected; bootConfirmed = 1;
        ObserveConfirmation(&device);
        CHECK(recordedStatus == want[injected - FaultGuardOpen] && recordedState == Ps4GuardFailed,
              "Pro display confirmation must preserve the guard failure");
        CHECK(!interopConfirmed && !copyConfirmed && !guardConfirmed && !g_StartCounted,
              "Pro display failure must withhold all healthy marks and retain the count through stop");
        orderly_stop();
        CHECK(unconfirmed == 1 && bootConfirmed == 1, "Pro display stop must preserve this failed attempt despite an earlier healthy boot");
        CHECK(!next_entry() && !g_EntryFullTable, "the Pro display image must always select its display-only table");
        orderly_stop();
        CHECK(unconfirmed == 1, "Pro display repeated stop must retain the failed attempt");
    }
    for (int restore = RestoreWrite; restore <= RestoreNoEffect; ++restore) {
        reset(FaultNone, &hw); unconfirmed = 0;
        CHECK(GuardCheckAndCountStart(TRUE) == STATUS_SUCCESS, "Pro display fault fixture must start with a durable count");
        fault = FaultGuardFlush; restoreFault = restore; bootConfirmed = 1;
        ObserveConfirmation(&device);
        CHECK(recordedStatus == STATUS_IO_DEVICE_ERROR && recordedState == Ps4GuardFailed,
              "Pro display rollback failure must preserve the original confirmation error");
        CHECK(restoreCalls == 1 && uncertainLogs == 1 && !restoreLogs && !copyConfirmed && !interopConfirmed && !guardConfirmed,
              "Pro display rollback failure must report persistence uncertainty and withhold healthy marks");
        CHECK(restoreStatus == (restore == RestoreWrite || restore == RestoreRead ? STATUS_ACCESS_DENIED :
              restore == RestoreFlush ? STATUS_IO_DEVICE_ERROR : STATUS_DATA_ERROR),
              "Pro display rollback diagnostic must retain its own error");
        orderly_stop();
        CHECK(unconfirmed == (restore == RestoreWrite || restore == RestoreNoEffect ? 0u : 1u),
              "Pro display stop must preserve the actual state left by failed rollback");
        CHECK(!next_entry(), "Pro display must retain its display-only table after uncertain rollback");
    }
    reset(FaultNone, &hw); unconfirmed = 0;
    CHECK(GuardCheckAndCountStart(TRUE) == STATUS_SUCCESS && unconfirmed == 1, "Pro display ordinary start must be counted");
    ObserveConfirmation(&device); orderly_stop();
    CHECK(recordedStatus == STATUS_SUCCESS && recordedState == Ps4Presented && unconfirmed == 0,
          "Pro display successful confirmation must clear the count and survive stop");
    CHECK(interopConfirmed && copyConfirmed == 1 && guardConfirmed == 1 && !g_StartCounted && !clearLogs,
          "Pro display must publish healthy marks only after persistence succeeds");
    CHECK(GuardConfirmStartDurable() == STATUS_SUCCESS && unconfirmed == 0,
          "Pro display guard confirmation must remain idempotent at zero");
    reset(FaultNone, &hw); unconfirmed = 0;
    CHECK(GuardCheckAndCountStart(TRUE) == STATUS_SUCCESS, "Pro display ordinary stop fixture must own its count");
    bootConfirmed = 1; orderly_stop();
    CHECK(unconfirmed == 0, "Pro display ordinary stop in a healthy boot must still return its own count");
    reset(FaultNone, &hw); unconfirmed = 0;
    CHECK(GuardCheckAndCountStart(TRUE) == STATUS_SUCCESS, "Pro display cold boot fixture must own its count");
    orderly_stop();
    CHECK(unconfirmed == 1, "Pro display stop without a healthy boot witness must retain its count");
    if (errors) return 1;
    puts("Pro display guard persistence, stop and confirmation checks passed");
    return 0;
}
#endif
