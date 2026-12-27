// SPDX-License-Identifier: MIT
#pragma once
// The Liverpool image owns a single adapter. Start/stop and display-only
// presents are serialized by dxgkrnl. Only snapshot during this start.
typedef struct _PS4_DISPLAY_STATS {
    ULONGLONG Frames, Regions, Copies, Bytes;
    BOOLEAN Collect;
} PS4_DISPLAY_STATS;
extern PS4_DISPLAY_STATS Ps4DisplayStats;

#ifdef PS4_START_IMPLEMENTATION
PS4_DISPLAY_STATS Ps4DisplayStats;

// An inherited POST surface must never alias pages managed by Windows.
static NTSTATUS Ps4CheckRamRange(ULONGLONG start, ULONGLONG bytes)
{
    PPHYSICAL_MEMORY_RANGE ranges;
    NTSTATUS status = STATUS_SUCCESS;
    ULONG i;
    if (!Ps4FrameRange(start, bytes) || KeGetCurrentIrql() != PASSIVE_LEVEL)
        return STATUS_DEVICE_CONFIGURATION_ERROR;
    ranges = MmGetPhysicalMemoryRanges();
    if (!ranges) return STATUS_INSUFFICIENT_RESOURCES;
    for (i = 0; ranges[i].BaseAddress.QuadPart || ranges[i].NumberOfBytes.QuadPart; ++i) {
        if (Ps4FrameOverlap(start, bytes, (ULONGLONG)ranges[i].BaseAddress.QuadPart,
                            (ULONGLONG)ranges[i].NumberOfBytes.QuadPart)) {
            status = STATUS_CONFLICTING_ADDRESSES;
            break;
        }
    }
    ExFreePool(ranges);
    return i == 0 && NT_SUCCESS(status) ? STATUS_DEVICE_CONFIGURATION_ERROR : status;
}

static NTSTATUS Ps4CheckFramebuffer(const BC250_DEVICE* device)
{
    return Ps4CheckRamRange((ULONGLONG)device->Post.PhysicAddress.QuadPart,
                            (ULONGLONG)device->Post.Height * device->Post.Pitch);
}

enum { Ps4Starting=1, Ps4Started, Ps4Presented, Ps4Failed, Ps4Stopped, Ps4GuardFailed };

// A best-effort snapshot only. Does not participate in stage selection or recovery.
// 8 DWORDs followed by 5 64-bit values. No addresses or user identifiers.
static void Ps4RecordStart(BC250_DEVICE* device, ULONG state, NTSTATUS status)
{
    HANDLE key;
    UNICODE_STRING name;
    LARGE_INTEGER now;
    const LVP_HW* hw = (const LVP_HW*)device->LiverpoolHw;
    ULONG data[18] = {0};
    if (state == Ps4Starting) RtlZeroMemory(&Ps4DisplayStats,sizeof(Ps4DisplayStats));
    Ps4DisplayStats.Collect = !device->FullWddm && (state == Ps4Started || state == Ps4Presented || state == Ps4GuardFailed);
    if (KeGetCurrentIrql()!=PASSIVE_LEVEL || !device->PhysicalDeviceObject ||
        (!Ps4Liverpool(device->PciId) && device->PciId != 0x99241002u)) return;
    data[0]=0x50533401u;
    data[1]=device->PciId;
    data[2]=state;
    data[3]=(ULONG)status;
    if (state == Ps4Started || state == Ps4Presented || state == Ps4GuardFailed) {
        data[4]=device->FullWddm ? 8u : hw && hw->Level ? hw->Reached : 0u;
        data[5]=device->Post.Width;
        data[6]=device->Post.Height;
        data[7]=device->Post.Pitch;
    }
    KeQuerySystemTime(&now);
    RtlCopyMemory(data+8,&now.QuadPart,8);
    RtlCopyMemory(data+10,&Ps4DisplayStats.Frames,8);
    RtlCopyMemory(data+12,&Ps4DisplayStats.Regions,8);
    RtlCopyMemory(data+14,&Ps4DisplayStats.Copies,8);
    RtlCopyMemory(data+16,&Ps4DisplayStats.Bytes,8);
    if (!NT_SUCCESS(IoOpenDeviceRegistryKey(device->PhysicalDeviceObject,
        PLUGPLAY_REGKEY_DRIVER,KEY_SET_VALUE,&key))) return;
    RtlInitUnicodeString(&name,L"Ps4DisplayStart");
    (void)ZwSetValueKey(key,&name,0,REG_BINARY,data,sizeof(data));
    ZwClose(key);
}
#endif
