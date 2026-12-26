// Read the mode on the primary Windows desktop. Never infer HDMI timing from
// resolution, EDID preferred modes, DWM composition or a present counter.
#pragma once
#include <dwmapi.h>
struct DesktopMode { UINT width,height,bpp,legacy,n,d,source; };
static bool usableRate(UINT n,UINT d) {
    return d && n>d && n<=1000ull*d;
}
API int PrimaryMode(DesktopMode *out) {
    if (!out) return 0;
    *out={};
    DEVMODEW dm{}; dm.dmSize=sizeof(dm);
    if (!EnumDisplaySettingsW(nullptr,ENUM_CURRENT_SETTINGS,&dm)) return 0;
    out->width=dm.dmPelsWidth; out->height=dm.dmPelsHeight; out->bpp=dm.dmBitsPerPel;
    out->legacy=dm.dmDisplayFrequency;
    if ((dm.dmFields&DM_DISPLAYFREQUENCY) && usableRate(out->legacy,1)) {
        out->n=out->legacy; out->d=1; out->source=1;
    }
    MONITORINFOEXW primary{}; primary.cbSize=sizeof(primary);
    if (!GetMonitorInfoW(MonitorFromPoint({0,0},MONITOR_DEFAULTTOPRIMARY),&primary)) return 1;
    // Query only on refresh, using bounded buffers. A hotplug can change the counts.
    for (int retry=0;retry<2;++retry) {
        UINT np=0,nm=0;
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS,&np,&nm) || !np || !nm || np>64 || nm>192) break;
        try {
            std::vector<DISPLAYCONFIG_PATH_INFO> paths(np);
            std::vector<DISPLAYCONFIG_MODE_INFO> modes(nm);
            LONG status=QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS,&np,paths.data(),&nm,modes.data(),nullptr);
            if (status==ERROR_INSUFFICIENT_BUFFER) continue;
            if (status) break;
            unsigned matched=0;
            for (UINT i=0;i<np;i++) {
                const auto &p=paths[i];
                DISPLAYCONFIG_SOURCE_DEVICE_NAME name{};
                name.header={DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,sizeof(name),p.sourceInfo.adapterId,p.sourceInfo.id};
                if (DisplayConfigGetDeviceInfo(&name.header) || lstrcmpiW(primary.szDevice,name.viewGdiDeviceName)) continue;
                if (++matched>1) { out->n=out->d=out->source=0;return 1; } // cloned targets may differ
                const auto &t=p.targetInfo;
                auto rate=t.refreshRate; UINT origin=2;
                if (t.modeInfoIdx<nm) {
                    const auto &m=modes[t.modeInfoIdx];
                    if (m.infoType==DISPLAYCONFIG_MODE_INFO_TYPE_TARGET && m.id==t.id &&
                        m.adapterId.LowPart==t.adapterId.LowPart && m.adapterId.HighPart==t.adapterId.HighPart) {
                        auto v=m.targetMode.targetVideoSignalInfo.vSyncFreq;
                        if (usableRate(v.Numerator,v.Denominator)) { rate=v;origin=3; }
                    }
                }
                if (usableRate(rate.Numerator,rate.Denominator)) {
                    out->n=rate.Numerator;out->d=rate.Denominator;out->source=origin;
                }
            }
        } catch (...) { return 1; }
        break;
    }
    return 1;
}
// Optional on stripped images. These are compositor counters, not physical vblanks.
API int CompositionCounters(ULONGLONG *frames,ULONGLONG *dropped) {
    static HMODULE mod=LoadLibraryExW(L"dwmapi.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    using Read=HRESULT (WINAPI *)(HWND,DWM_TIMING_INFO *);
    static Read read=mod?reinterpret_cast<Read>(GetProcAddress(mod,"DwmGetCompositionTimingInfo")):nullptr;
    DWM_TIMING_INFO t{};t.cbSize=sizeof(t);
    if (!read || !frames || !dropped || FAILED(read(nullptr,&t))) return 0;
    *frames=t.cFramesDisplayed; *dropped=t.cFramesDropped; return 1;
}
