// SPDX-License-Identifier: MIT
#pragma once
// Snapshot the EDK II handoff for an offline report. No firmware, user data,
// physical addresses, indirect register accesses, or GPU writes.
static __inline void GladiusRecord(_In_ BC250_DEVICE *dev, ULONG location, ULONG memMiB,
    ULONG pitch, BOOLEAN interrupt, BOOLEAN message, BOOLEAN usable)
{
    HANDLE key;
    UNICODE_STRING name;
    ULONG first = location & 0xffff, last = location >> 16;
    ULONG range = last >= first ? (last-first+1)*16u : 0;
    ULONG values[7];
    values[0]=0x99240001u;
    values[1]=range;
    values[2]=memMiB;
    values[3]=pitch;
    values[4]=!interrupt ? 0u : message ? 2u : 1u;
    values[5]=usable ? 1u : 0u;
    values[6]=(dev->Post.Width && dev->Post.Height && dev->Post.PhysicAddress.QuadPart) ? 1u : 0u;
    if (KeGetCurrentIrql()!=PASSIVE_LEVEL || !NT_SUCCESS(IoOpenDeviceRegistryKey(dev->PhysicalDeviceObject,
        PLUGPLAY_REGKEY_DRIVER,KEY_SET_VALUE,&key))) return;
    RtlInitUnicodeString(&name,L"GladiusLastProbe");
    (void)ZwSetValueKey(key,&name,0,REG_BINARY,values,sizeof(values));
    ZwClose(key);
}
