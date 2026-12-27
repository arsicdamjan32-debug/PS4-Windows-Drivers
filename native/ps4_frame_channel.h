// SPDX-License-Identifier: MIT
#pragma once
// Per-launch WGL / Win32 WSI completion times. Shared by x86, x64 and
// src/PresentChannel.cs. No kernel pointers, handles, offsets or commands.
// Everything in the mapping is untrusted, including the consumer cursor.
#include <windows.h>
#include <stddef.h>

#define PS4_FC_CAPACITY 2048u
#define PS4_FC_MAGIC 0x3143504cu /* LPC1 */
#define PS4_FC_WGL 3u
#define PS4_FC_WGL_GDI 4u
#define PS4_FC_VK 5u
#define PS4_FC_VK_GDI 6u

typedef struct ps4_fc_entry {
    LONGLONG qpc;
    ULONG source;
    ULONG window; /* opaque stream key, never dereferenced or persisted */
} ps4_fc_entry;

typedef struct ps4_frame_channel {
    ULONG magic, version, bytes, capacity;
    volatile LONG pid, enabled, writing, written, consumed, dropped;
    LONGLONG frequency;
    ULONG reserved[4];
    ps4_fc_entry entries[PS4_FC_CAPACITY];
} ps4_frame_channel;

typedef char ps4_fc_wire_check[offsetof(ps4_frame_channel,entries)==64 &&
    sizeof(ps4_fc_entry)==16 && sizeof(ps4_frame_channel)==32832 ? 1 : -1];

static inline void ps4_fc_close(ps4_frame_channel *page)
{
    if (page) UnmapViewOfFile(page);
}

static inline ps4_frame_channel *ps4_fc_open(void)
{
    WCHAR name[80] = L"Local\\Liverpool.Present.";
    const DWORD start = (DWORD)(sizeof(L"Local\\Liverpool.Present.") / sizeof(WCHAR) - 1);
    LARGE_INTEGER frequency;
    if (GetEnvironmentVariableW(L"PS4_PRESENT_CHANNEL", name+start, 33) != 32)
        return NULL;
    for (DWORD i = start; i < start+32; ++i) {
        WCHAR c = name[i];
        if ((c < L'0' || c > L'9') && (c < L'a' || c > L'f')) return NULL;
    }
    HANDLE map = OpenFileMappingW(FILE_MAP_WRITE, FALSE, name);
    if (!map) return NULL;
    ps4_frame_channel *page = (ps4_frame_channel *)MapViewOfFile(map, FILE_MAP_WRITE, 0, 0, sizeof(ps4_frame_channel));
    CloseHandle(map);
    if (!page) return NULL;
    if (page->magic != PS4_FC_MAGIC || page->version != 1 || page->bytes != sizeof(*page) ||
        page->capacity != PS4_FC_CAPACITY || !QueryPerformanceFrequency(&frequency) ||
        page->frequency != frequency.QuadPart) {
        ps4_fc_close(page);
        return NULL;
    }
    return page;
}

// One nonblocking producer at a time. A simultaneous swapchain never waits
// on the HUD. The consumer releases records after copying them. On overflow
// drop the new sample and make the gap visible to the statistics window.
static inline void ps4_fc_publish(ps4_frame_channel *page, ULONG source, HWND window)
{
    if (!page || page->enabled != 1 || (DWORD)page->pid != GetCurrentProcessId() ||
        source < PS4_FC_WGL || source > PS4_FC_VK_GDI || !window) return;
    if (InterlockedCompareExchange(&page->writing, 1, 0) != 0) {
        InterlockedIncrement(&page->dropped);
        return;
    }
    LARGE_INTEGER qpc;
    const ULONG write = (ULONG)page->written;
    if (write - (ULONG)page->consumed >= PS4_FC_CAPACITY || !QueryPerformanceCounter(&qpc)) {
        InterlockedIncrement(&page->dropped);
    } else if (page->enabled == 1 && (DWORD)page->pid == GetCurrentProcessId()) {
        ps4_fc_entry *entry = &page->entries[write % PS4_FC_CAPACITY];
        entry->qpc = qpc.QuadPart;
        entry->source = source;
        entry->window = (ULONG)(ULONG_PTR)window;
        InterlockedExchange(&page->written, (LONG)(write + 1u));
    }
    InterlockedExchange(&page->writing, 0);
}
