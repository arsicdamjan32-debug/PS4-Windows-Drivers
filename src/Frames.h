// PID-filtered present timestamps. The secondary ETW provider is enabled only
// if a launched game has no DXGI events. This never observes compositor FPS.
#include <evntrace.h>
#include <evntcons.h>
#pragma comment(lib,"advapi32.lib")
struct FrameTrace {
    struct { EVENT_TRACE_PROPERTIES info; wchar_t name[96]; } props{};
    TRACEHANDLE session{}, reader{INVALID_PROCESSTRACE_HANDLE};
    HANDLE thread{};
    DWORD pid{};
    SRWLOCK lock=SRWLOCK_INIT;
    LONG64 ticks[2048]{};
    unsigned read{},write{},lost{},source{};
    static GUID KernelProvider(){return {0x802ec45a,0x1e99,0x4b83,{0x99,0x20,0x87,0xc9,0x82,0x77,0xba,0x9d}};}
    static bool KernelPresent(const EVENT_RECORD* r){
        // Microsoft-Windows-DxgKrnl manifest, Present 184 v1. Check the
        // complete payload before reading Flags and ReturnStatus. The trace
        // follows the provider's pointer width, including 32-bit applications.
        const auto& h=r->EventHeader;
        if(h.ProviderId!=KernelProvider() || h.EventDescriptor.Id!=184 || h.EventDescriptor.Version!=1)return false;
        const unsigned bytes=(h.Flags&EVENT_HEADER_FLAG_32_BIT_HEADER)?4:8;
        if(r->UserDataLength!=20+3*bytes)return false;
        UINT fields[2];
        memcpy(fields,static_cast<const BYTE*>(r->UserData)+12+bytes,sizeof(fields));
        // WDK d3dkmthk.h D3DKMT_PRESENTFLAGS. Accept real blits/flips,
        // exclude color fills, suppressed flips and token-only submissions.
        constexpr UINT blt=1,fill=2,flip=4,skipFlip=8,tokenOnly=0x00200000;
        return fields[1]==0 && (fields[0]&(blt|flip)) && !(fields[0]&(fill|skipFlip|tokenOnly));
    }
    static void WINAPI Record(EVENT_RECORD* r){
        auto t=static_cast<FrameTrace*>(r->UserContext);
        auto& h=r->EventHeader;
        // Microsoft-Windows-DXGI event 42. Ignore DXGI_PRESENT_TEST.
        if(h.ProcessId!=t->pid || !r->UserData)return;
        bool dxgi=h.EventDescriptor.Id==42 && h.ProviderId==Provider();
        if(dxgi){
            UINT offset=(h.Flags&EVENT_HEADER_FLAG_32_BIT_HEADER)?4:8,flags;
            if(r->UserDataLength<offset+4)return;
            memcpy(&flags,static_cast<BYTE*>(r->UserData)+offset,4);
            if(flags&DXGI_PRESENT_TEST)return;
        }else if(!KernelPresent(r))return;
        AcquireSRWLockExclusive(&t->lock);
        // The same frame can appear on both providers. Prefer DXGI and
        // discard queued fallback samples if it starts after a loading screen.
        if(!dxgi && t->source==1){ReleaseSRWLockExclusive(&t->lock);return;}
        if(dxgi && t->source==2)t->read=t->write;
        t->source=dxgi?1u:2u;
        if(t->write-t->read==2048){++t->read;++t->lost;}
        t->ticks[t->write++%2048]=h.TimeStamp.QuadPart;
        ReleaseSRWLockExclusive(&t->lock);
    }
    static GUID Provider(){return {0xca11c036,0x0102,0x4a2d,{0xa6,0xad,0xf0,0x3c,0xfe,0xd5,0xd3,0xc9}};}
    static DWORD WINAPI Pump(void* arg){
        auto t=static_cast<FrameTrace*>(arg);
        return ProcessTrace(&t->reader,1,nullptr,nullptr);
    }
    ULONG Enable(GUID provider,USHORT eventId,ULONGLONG keyword){
        EVENT_FILTER_EVENT_ID event{TRUE,0,1,{eventId}};
        EVENT_FILTER_DESCRIPTOR filters[2]={
            {reinterpret_cast<ULONGLONG>(&pid),sizeof(pid),EVENT_FILTER_TYPE_PID},
            {reinterpret_cast<ULONGLONG>(&event),sizeof(event),EVENT_FILTER_TYPE_EVENT_ID}};
        ENABLE_TRACE_PARAMETERS params{};params.Version=ENABLE_TRACE_PARAMETERS_VERSION_2;
        params.FilterDescCount=2;params.EnableFilterDesc=filters;
        ULONG status=EnableTraceEx2(session,&provider,EVENT_CONTROL_CODE_ENABLE_PROVIDER,TRACE_LEVEL_INFORMATION,keyword,0,1000,&params);
        if(status==ERROR_INVALID_PARAMETER && eventId==42){
            // Older runtimes may support only the PID filter. Never enable
            // the kernel provider without both filters.
            params.FilterDescCount=1;
            status=EnableTraceEx2(session,&provider,EVENT_CONTROL_CODE_ENABLE_PROVIDER,TRACE_LEVEL_INFORMATION,keyword,0,1000,&params);
        }
        return status;
    }
    ULONG Start(DWORD id){
        pid=id;
        auto& p=props.info;
        p.Wnode.BufferSize=sizeof(props);p.Wnode.Flags=WNODE_FLAG_TRACED_GUID;
        p.Wnode.ClientContext=1;p.LogFileMode=EVENT_TRACE_REAL_TIME_MODE;
        p.BufferSize=16;p.MinimumBuffers=4;p.MaximumBuffers=32;p.FlushTimer=1;
        p.LoggerNameOffset=sizeof(p);
        wchar_t name[96];swprintf_s(name,L"Liverpool.Frames.%lu",GetCurrentProcessId());
        TRACEHANDLE handle=0;
        ULONG error=StartTraceW(&handle,name,&p);
        if(error)return error;
        session=handle;
        EVENT_TRACE_LOGFILEW log{};log.LoggerName=name;log.Context=this;
        log.EventRecordCallback=Record;
        log.ProcessTraceMode=PROCESS_TRACE_MODE_REAL_TIME|PROCESS_TRACE_MODE_EVENT_RECORD|PROCESS_TRACE_MODE_RAW_TIMESTAMP;
        reader=OpenTraceW(&log);
        if(reader==INVALID_PROCESSTRACE_HANDLE)return GetLastError();
        error=Enable(Provider(),42,0);
        if(error)return error;
        thread=CreateThread(nullptr,0,Pump,this,0,nullptr);
        return thread?ERROR_SUCCESS:GetLastError();
    }
    ~FrameTrace(){
        if(session)ControlTraceW(session,nullptr,&props.info,EVENT_TRACE_CONTROL_STOP);
        if(reader!=INVALID_PROCESSTRACE_HANDLE)CloseTrace(reader);
        if(thread){WaitForSingleObject(thread,INFINITE);CloseHandle(thread);}
    }
};
API FrameTrace* TraceFrames(DWORD pid,ULONG* error){
    if(!pid){*error=ERROR_INVALID_PARAMETER;return nullptr;}
    auto t=new(std::nothrow) FrameTrace();
    *error=t?t->Start(pid):ERROR_OUTOFMEMORY;
    if(*error){delete t;return nullptr;}
    return t;
}
API ULONG TryKernelPresents(FrameTrace* t){
    // Microsoft-Windows-DxgKrnl keyword Present from the Windows manifest.
    return t?t->Enable(FrameTrace::KernelProvider(),184,0x08000000):ERROR_INVALID_PARAMETER;
}
API int ReadFrameEvents(FrameTrace* t,LONG64* ticks,int capacity,unsigned* lost,unsigned* source){
    if(!t||!ticks||!lost||capacity<1||capacity>2048)return 0;
    AcquireSRWLockExclusive(&t->lock);
    int n=0;
    while(n<capacity && t->read!=t->write)ticks[n++]=t->ticks[t->read++%2048];
    *lost=t->lost;t->lost=0;
    if(source)*source=t->source;
    ReleaseSRWLockExclusive(&t->lock);
    return n;
}
API int ReadFrames(FrameTrace* t,LONG64* ticks,int capacity,unsigned* lost){
    return ReadFrameEvents(t,ticks,capacity,lost,nullptr);
}
API void EndFrames(FrameTrace* t){delete t;}
