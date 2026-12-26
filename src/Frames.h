// PID-filtered DXGI Present start timestamps. Only start on explicit opt-in.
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
    unsigned read{},write{},lost{};
    static void WINAPI Record(EVENT_RECORD* r){
        auto t=static_cast<FrameTrace*>(r->UserContext);
        auto& h=r->EventHeader;
        // Microsoft-Windows-DXGI event 42. Ignore DXGI_PRESENT_TEST.
        if(h.ProcessId!=t->pid || h.EventDescriptor.Id!=42 || h.ProviderId!=Provider())return;
        UINT offset=(h.Flags&EVENT_HEADER_FLAG_32_BIT_HEADER)?4:8,flags;
        if(!r->UserData || r->UserDataLength<offset+4)return;
        memcpy(&flags,static_cast<BYTE*>(r->UserData)+offset,4);
        if(flags&DXGI_PRESENT_TEST)return;
        AcquireSRWLockExclusive(&t->lock);
        if(t->write-t->read==2048){++t->read;++t->lost;}
        t->ticks[t->write++%2048]=h.TimeStamp.QuadPart;
        ReleaseSRWLockExclusive(&t->lock);
    }
    static GUID Provider(){return {0xca11c036,0x0102,0x4a2d,{0xa6,0xad,0xf0,0x3c,0xfe,0xd5,0xd3,0xc9}};}
    static DWORD WINAPI Pump(void* arg){
        auto t=static_cast<FrameTrace*>(arg);
        return ProcessTrace(&t->reader,1,nullptr,nullptr);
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
        EVENT_FILTER_DESCRIPTOR filter{reinterpret_cast<ULONGLONG>(&pid),sizeof(pid),EVENT_FILTER_TYPE_PID};
        ENABLE_TRACE_PARAMETERS params{};params.Version=ENABLE_TRACE_PARAMETERS_VERSION_2;
        params.FilterDescCount=1;params.EnableFilterDesc=&filter;
        GUID provider=Provider();
        error=EnableTraceEx2(session,&provider,EVENT_CONTROL_CODE_ENABLE_PROVIDER,TRACE_LEVEL_INFORMATION,0,0,1000,&params);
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
API int ReadFrames(FrameTrace* t,LONG64* ticks,int capacity,unsigned* lost){
    if(!t||!ticks||!lost||capacity<1||capacity>2048)return 0;
    AcquireSRWLockExclusive(&t->lock);
    int n=0;
    while(n<capacity && t->read!=t->write)ticks[n++]=t->ticks[t->read++%2048];
    *lost=t->lost;t->lost=0;
    ReleaseSRWLockExclusive(&t->lock);
    return n;
}
API void EndFrames(FrameTrace* t){delete t;}
