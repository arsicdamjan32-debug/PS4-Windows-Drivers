// SPDX-License-Identifier: MIT
#pragma once
#include "ps4_probe.h"
PS4GPU_PROBE Ps4Probe;
static ULONG Ps4IrqMask;

_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4ProbeBegin(void)
{
    RtlZeroMemory(&Ps4Probe,sizeof(Ps4Probe));
    Ps4Probe.ProbeStatus = (unsigned)STATUS_DEVICE_NOT_READY;
    Ps4IrqMask = 0;
}

// Called before publishing StartDevice success or failure. This record also
// survives a failed start, when a KMT escape may no longer be possible.
_IRQL_requires_(PASSIVE_LEVEL)
static void Ps4ProbePublish(BC250_DEVICE* Device, NTSTATUS StartStatus)
{
    HANDLE key;
    UNICODE_STRING name;
    LARGE_INTEGER now;
    ULONG record[16] = {PS4_PROBE_MAGIC,Device->PciId};
    if (!Device->PhysicalDeviceObject || KeGetCurrentIrql()!=PASSIVE_LEVEL ||
        (!Ps4Liverpool(Device->PciId) && Device->PciId!=0x99241002u)) return;
    RtlCopyMemory(record+2,&Ps4Probe,sizeof(Ps4Probe));
    record[9] = Ps4IrqMask;
    record[10] = Device->Post.Width;
    record[11] = Device->Post.Height;
    KeQuerySystemTime(&now);
    RtlCopyMemory(record+12,&now,8);
    record[14] = Device->Post.Pitch;
    record[15] = (ULONG)StartStatus;
    if (!NT_SUCCESS(IoOpenDeviceRegistryKey(Device->PhysicalDeviceObject,PLUGPLAY_REGKEY_DRIVER,KEY_SET_VALUE,&key))) return;
    RtlInitUnicodeString(&name,L"Ps4GpuHandoff");
    (void)ZwSetValueKey(key,&name,0,REG_BINARY,record,sizeof(record));
    ZwClose(key);
}
