// SPDX-License-Identifier: MIT
#pragma once
// Private helpers for liverpool_hw.c. This image owns one PS4 display adapter.
// Called only on serialized PASSIVE_LEVEL start/confirmation paths. A reset
// authorizes archiving one *particular* failed attempt, never a GPU start.
static ULONG g_RecoverLevel, g_RecoverArm;
static BOOLEAN g_FirstDisplay, g_FirstChecked;
static NTSTATUS g_FirstResult;
static ULONG g_FirstProblem;

static BOOLEAN Ps4StageReceipt(BC250_DEVICE* Device, ULONG Level, ULONG Arm)
{
    HANDLE key;
    ULONG level, token, receipt, install;
    BOOLEAN ok;
    if (!Arm || Arm > MAXLONG || (Level && Level != LVP_STAGE_FULL_TABLE)) return FALSE;
    if (!NT_SUCCESS(IoOpenDeviceRegistryKey(Device->PhysicalDeviceObject, PLUGPLAY_REGKEY_DRIVER,
                                           KEY_QUERY_VALUE, &key))) return FALSE;
    ok = NT_SUCCESS(ReadValue(key, LVP_VALUE_STAGE, &level)) && level == Level &&
         NT_SUCCESS(ReadValue(key, LVP_VALUE_ARM, &token)) && token == Arm &&
         NT_SUCCESS(ReadValue(key, Level ? L"Ps4GpuRequestArm" : L"Ps4GpuRecoverArm", &receipt)) && receipt == Arm;
    if (ok && Level)
        ok = NT_SUCCESS(ReadValue(key, L"Ps4GpuInstallArm", &install)) && install == Arm;
    ZwClose(key);
    return ok;
}

static void Ps4CaptureRecovery(BC250_DEVICE* Device)
{
    ULONG arm, level, unused;
    if (!NT_SUCCESS(DriverStateRawNumber(LVP_VALUE_TRYING, &level)) ||
        !(level & ~LVP_RECORD_HANDLED) || (level & ~LVP_RECORD_HANDLED) > LVP_STAGE_FULL_TABLE ||
        !NT_SUCCESS(DriverStateRawNumber(LVP_VALUE_TRYING_ARM, &arm)) ||
        DriverStateRawNumber(LVP_VALUE_FULL_ARM, &unused) != STATUS_OBJECT_NAME_NOT_FOUND ||
        !Ps4StageReceipt(Device, 0, arm)) return;
    g_RecoverLevel = level;
    g_RecoverArm = arm;
}

static NTSTATUS Ps4CheckRetirement(BC250_DEVICE* Device, HANDLE Key, ULONG Level, ULONG Arm)
{
    ULONG value;
    if (!Ps4StageReceipt(Device, 0, Arm) ||
        !NT_SUCCESS(ReadValue(Key, LVP_PS4_UNCONFIRMED, &value)) || value != 0 ||
        ReadValue(Key, LVP_VALUE_FULL_ARM, &value) != STATUS_OBJECT_NAME_NOT_FOUND ||
        !NT_SUCCESS(ReadValue(Key, LVP_VALUE_TRYING, &value)) || value != Level ||
        !NT_SUCCESS(ReadValue(Key, LVP_VALUE_TRYING_ARM, &value)) || value != Arm)
        return STATUS_INVALID_DEVICE_STATE;
    return STATUS_SUCCESS;
}

// Flush an archive before removing anything. Both values must be absent on
// readback. A power cut between deletes can only leave a blocking record.
static NTSTATUS Ps4RetireAttempt(BC250_DEVICE* Device, ULONG Level, ULONG Arm)
{
    ULONG data[6] = {0x50535201u, Device->PciId, Level, Arm, 0, 0}, unused;
    HANDLE key;
    LARGE_INTEGER now;
    UNICODE_STRING name;
    NTSTATUS status = DriverStateOpenData(&key);
    if (!NT_SUCCESS(status)) return status;
    status = Ps4CheckRetirement(Device, key, Level, Arm);
    if (NT_SUCCESS(status)) {
        KeQuerySystemTime(&now);
        RtlCopyMemory(data + 4, &now, 8);
        RtlInitUnicodeString(&name, L"Ps4GpuLastAttempt");
        status = ZwSetValueKey(key, &name, 0, REG_BINARY, data, sizeof(data));
        if (NT_SUCCESS(status)) status = ZwFlushKey(key);
        if (NT_SUCCESS(status)) status = Ps4CheckRetirement(Device, key, Level, Arm);
    }
    if (NT_SUCCESS(status)) {
        RtlInitUnicodeString(&name, LVP_VALUE_TRYING);
        status = ZwDeleteValueKey(key, &name);
        if (NT_SUCCESS(status)) {
            RtlInitUnicodeString(&name, LVP_VALUE_TRYING_ARM);
            status = ZwDeleteValueKey(key, &name);
            if (NT_SUCCESS(status)) status = ZwFlushKey(key);
            if (NT_SUCCESS(status) &&
                (ReadValue(key, LVP_VALUE_TRYING, &unused) != STATUS_OBJECT_NAME_NOT_FOUND ||
                 ReadValue(key, LVP_VALUE_TRYING_ARM, &unused) != STATUS_OBJECT_NAME_NOT_FOUND))
                status = STATUS_DATA_ERROR;
            if (!NT_SUCCESS(status)) {
                // Restore only absent values. Never overwrite a newer record.
                if (ReadValue(key, LVP_VALUE_TRYING_ARM, &unused) == STATUS_OBJECT_NAME_NOT_FOUND)
                    (void)WriteValue(key, LVP_VALUE_TRYING_ARM, Arm);
                if (ReadValue(key, LVP_VALUE_TRYING, &unused) == STATUS_OBJECT_NAME_NOT_FOUND)
                    (void)WriteValue(key, LVP_VALUE_TRYING, Level);
                (void)ZwFlushKey(key);
            }
        }
    }
    ZwClose(key);
    return status;
}
