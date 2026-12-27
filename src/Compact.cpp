// Native alternative for images without .NET, PowerShell, WMI or PDH.
#define WIN32_LEAN_AND_MEAN
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <commdlg.h>
#include <winternl.h>
#include <d3dkmthk.h>
#include <cwchar>
#include "Telemetry.h"

static HWND launch,profile;
static HFONT font,title;
static PS4GPU_QUERY snapshot;
static PS4GPU_DIAGNOSTICS detail;
static unsigned sensor;
static bool supported(const wchar_t* id,unsigned& pci){
    const wchar_t prefix[]=L"PCI\\VEN_1002&DEV_";
    const size_t pos=sizeof(prefix)/sizeof(prefix[0])-1;
    if(_wcsnicmp(id,prefix,pos)!=0 || wcslen(id)<pos+4)return false;
    if(id[pos+4] && id[pos+4]!=L'&' && id[pos+4]!=L'\\')return false;
    if(!wcsncmp(id+pos,L"9924",4))pci=0x99241002u;
#ifndef PRO_ONLY
    else if(!wcsncmp(id+pos,L"9920",4))pci=0x99201002u;
    else if(!wcsncmp(id+pos,L"9922",4))pci=0x99221002u;
    else if(!wcsncmp(id+pos,L"9923",4))pci=0x99231002u;
#endif
    else return false;
    return true;
}
static bool sample(){
    snapshot={};detail={};sensor=0;
    DISPLAY_DEVICEW d{};d.cb=sizeof(d);unsigned pci=0;
    for(DWORD i=0;EnumDisplayDevicesW(nullptr,i,&d,0);i++){
        if(!(d.StateFlags&DISPLAY_DEVICE_PRIMARY_DEVICE))continue;
        if(!supported(d.DeviceID,pci))return false;
        HDC dc=CreateDCW(L"DISPLAY",d.DeviceName,nullptr,nullptr);
        if(!dc)return false;
        D3DKMT_OPENADAPTERFROMHDC a{};a.hDc=dc;auto status=D3DKMTOpenAdapterFromHdc(&a);DeleteDC(dc);
        if(status<0)return false;
        unsigned version=0;
        const bool ok=LiverpoolTelemetry::query(a.hAdapter,pci,version,detail,status)!=0;
        const auto& q=detail.Base;
        if(ok){
            snapshot=q;
            if(q.Power==1 && (q.Caps&PS4GPU_POWER)){
                if(q.Caps&PS4GPU_TEMPERATURE)sensor=q.Temperature;
                D3DKMT_ADAPTER_PERFDATA data{};
                D3DKMT_QUERYADAPTERINFO info{a.hAdapter,KMTQAITYPE_ADAPTERPERFDATA,&data,sizeof(data)};
                if(D3DKMTQueryAdapterInfo(&info)>=0 && data.Temperature && data.Temperature<=1500)sensor=data.Temperature;
            }
        }
        D3DKMT_CLOSEADAPTER close{a.hAdapter};D3DKMTCloseAdapter(&close);return ok;
    }
    return false;
}
static bool ready(){return (snapshot.Caps&(PS4GPU_WDDM|PS4GPU_POWER))==(PS4GPU_WDDM|PS4GPU_POWER) && snapshot.Power==1;}
static void play(HWND w){
    wchar_t path[MAX_PATH]={};OPENFILENAMEW picker{};picker.lStructSize=sizeof(picker);picker.hwndOwner=w;
    picker.lpstrFile=path;picker.nMaxFile=MAX_PATH;picker.lpstrFilter=L"Game executable\0*.exe\0\0";
    picker.Flags=OFN_FILEMUSTEXIST|OFN_PATHMUSTEXIST|OFN_NOCHANGEDIR;
    if(!GetOpenFileNameW(&picker) || !sample() || !ready())return;
    if(!wcsrchr(path,L'.') || _wcsicmp(wcsrchr(path,L'.'),L".exe"))return;
    const wchar_t* cap[]={nullptr,L"30",L"60",L"0",L"0"};
    int n=static_cast<int>(SendMessageW(profile,CB_GETCURSEL,0,0));if(n<0 || n>4)return;
    // Private launcher process only. No registry or system-wide environment changes.
    SetEnvironmentVariableW(L"AMDGPU_WDDM_FRAME_RATE_LIMIT",cap[n]);
    SetEnvironmentVariableW(L"AMDGPU_WDDM_VSYNC",n==0?nullptr:n<3?L"1":L"0");
    SetEnvironmentVariableW(L"AMDGPU_WDDM_MAX_FRAME_LATENCY",n==0?nullptr:n==4?L"1":L"2");
    wchar_t dir[MAX_PATH];wcscpy_s(dir,path);dir[picker.nFileOffset]=0;
    STARTUPINFOW si{};si.cb=sizeof(si);PROCESS_INFORMATION pi{};
    if(CreateProcessW(path,nullptr,nullptr,nullptr,FALSE,0,nullptr,dir,&si,&pi)){
        CloseHandle(pi.hThread);CloseHandle(pi.hProcess);
    }else MessageBoxW(w,L"Windows could not start the selected game.",L"Liverpool",MB_ICONWARNING);
}
static LRESULT CALLBACK Window(HWND w,UINT msg,WPARAM wp,LPARAM lp){
    switch(msg){
    case WM_CREATE:{
        font=CreateFontW(-17,0,0,0,500,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Segoe UI");
        title=CreateFontW(-28,0,0,0,700,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Segoe UI");
        profile=CreateWindowW(L"COMBOBOX",nullptr,WS_CHILD|WS_VISIBLE|CBS_DROPDOWNLIST,24,164,230,180,w,nullptr,nullptr,nullptr);
        launch=CreateWindowW(L"BUTTON",L"Choose game",WS_CHILD|WS_VISIBLE|BS_OWNERDRAW,270,161,214,34,w,(HMENU)1,nullptr,nullptr);
        SendMessageW(profile,WM_SETFONT,(WPARAM)font,TRUE);
        const wchar_t* names[]={L"Driver defaults",L"Power Saver",L"Balanced",L"Performance",L"Competitive"};
        for(auto name:names)SendMessageW(profile,CB_ADDSTRING,0,(LPARAM)name);
        SendMessageW(profile,CB_SETCURSEL,0,0);SetTimer(w,1,2000,nullptr);SendMessageW(w,WM_TIMER,1,0);return 0;}
    case WM_TIMER:
        if(!IsIconic(w)){sample();EnableWindow(launch,ready());InvalidateRect(w,nullptr,FALSE);}return 0;
    case WM_COMMAND:if(LOWORD(wp)==1)play(w);return 0;
    case WM_DRAWITEM:{auto s=reinterpret_cast<DRAWITEMSTRUCT*>(lp);SetDCBrushColor(s->hDC,ready()?RGB(205,20,49):RGB(57,57,64));
        FillRect(s->hDC,&s->rcItem,(HBRUSH)GetStockObject(DC_BRUSH));SetBkMode(s->hDC,TRANSPARENT);SetTextColor(s->hDC,RGB(245,245,245));
        auto old=SelectObject(s->hDC,font);DrawTextW(s->hDC,L"Choose game",-1,&s->rcItem,DT_CENTER|DT_VCENTER|DT_SINGLELINE);SelectObject(s->hDC,old);return TRUE;}
    case WM_PAINT:{PAINTSTRUCT ps;auto dc=BeginPaint(w,&ps);RECT r;GetClientRect(w,&r);
        SetDCBrushColor(dc,RGB(25,25,28));FillRect(dc,&r,(HBRUSH)GetStockObject(DC_BRUSH));SetBkMode(dc,TRANSPARENT);
        auto old=SelectObject(dc,title);SetTextColor(dc,RGB(255,60,85));TextOutW(dc,22,16,L"///  LIVERPOOL",14);
        SelectObject(dc,font);SetTextColor(dc,RGB(245,245,245));wchar_t line[128];
        if(snapshot.Pci)swprintf_s(line,L"PS4 %s   /   1002:%04X   /   %u x %u   /   %s",snapshot.Pci==0x99241002u?L"Pro":snapshot.Pci==0x99231002u?L"Slim":L"Fat",snapshot.Pci>>16,snapshot.Width,snapshot.Height,ready()?L"WDDM active":L"Inactive 3D");
        else wcscpy_s(line,L"Waiting for a matching Liverpool display driver");
        TextOutW(dc,24,68,line,(int)wcslen(line));
        if(snapshot.Pci)swprintf_s(line,L"%llu adapter presents   /   %s",snapshot.Presents,snapshot.Interrupt==2?L"MSI":snapshot.Interrupt==1?L"Line IRQ":L"IRQ unknown");
        else wcscpy_s(line,L"Game launching requires an active Stage 8 adapter.");
        TextOutW(dc,24,98,line,(int)wcslen(line));if(sensor){swprintf_s(line,L"APU   %u.%u C",sensor/10,sensor%10);TextOutW(dc,340,98,line,(int)wcslen(line));}
        if(detail.DiagnosticCaps&PS4_DIAG_WDDM)
            swprintf_s(line,L"%llu flips   /   %llu SDMA blits   /   %llu resets",detail.PageFlips,detail.SdmaBlits,detail.Recoveries);
        else if(detail.DiagnosticCaps&PS4_DIAG_DESKTOP)
            swprintf_s(line,L"Desktop   /   %llu regions   /   %llu MiB copied",detail.CopyRects,detail.CopyBytes>>20);
        else line[0]=0;
        SetTextColor(dc,RGB(181,181,187));TextOutW(dc,24,126,line,(int)wcslen(line));
        SelectObject(dc,old);EndPaint(w,&ps);return 0;}
    case WM_DESTROY:KillTimer(w,1);DeleteObject(font);DeleteObject(title);PostQuitMessage(0);return 0;
    }
    return DefWindowProcW(w,msg,wp,lp);
}
int WINAPI wWinMain(HINSTANCE h,HINSTANCE,PWSTR arg,int){
    bool test=!wcsncmp(arg,L"--self-test",11);unsigned pci=0;
    if(test && (!supported(L"PCI\\VEN_1002&DEV_9924&SUBSYS_1234",pci) || pci!=0x99241002u || supported(L"PCI\\VEN_1002&DEV_99240",pci)))return 1;
    if(test){
        bool fat=supported(L"PCI\\VEN_1002&DEV_9920",pci);
#ifdef PRO_ONLY
        if(fat)return 5;
#else
        if(!fat)return 5;
#endif
    }
    WNDCLASSW c{};c.hInstance=h;c.lpfnWndProc=Window;c.lpszClassName=L"LiverpoolNative";c.hCursor=LoadCursorW(nullptr,IDC_ARROW);
    if(!RegisterClassW(&c))return 2;
    auto w=CreateWindowW(c.lpszClassName,L"Liverpool   /   Compact",WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX,CW_USEDEFAULT,CW_USEDEFAULT,526,260,nullptr,nullptr,h,nullptr);
    if(!w || !launch || !profile)return 3;
    if(test){bool blocked=!IsWindowEnabled(launch);DestroyWindow(w);return blocked?0:4;}
    ShowWindow(w,SW_SHOW);MSG m;while(GetMessageW(&m,nullptr,0,0)>0){TranslateMessage(&m);DispatchMessageW(&m);}return 0;
}
