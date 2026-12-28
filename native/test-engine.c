// Host-only tests of the generated stage sequence with simulated device and registry calls.
#include <assert.h>
#include <stdio.h>
#include <wchar.h>
#include <string.h>
#include "liverpool_pure.h"
typedef unsigned long ULONG;
typedef unsigned char BOOLEAN,UCHAR;
typedef int NTSTATUS,HANDLE;
typedef struct { long long QuadPart; } PHYSICAL_ADDRESS;
typedef struct {
    ULONG Level,Reached,WritesRefused,OutOfRange,InterruptIsMessage,MmioBytes;
    PHYSICAL_ADDRESS MmioPhysical;
    volatile UCHAR *Mmio;
} LVP_HW;
typedef struct { LVP_HW *LiverpoolHw; ULONG PciId; } BC250_DEVICE;
static int failStep,failMap,flushStatus,writeStatus,code,calls,stops;
static ULONG step,arm;
static UCHAR page[4096];
#define TRUE 1
#define FALSE 0
#define _Inout_
#define NT_SUCCESS(s) ((s)>=0)
#define STATUS_SUCCESS 0
#define STATUS_PENDING 259
#define STATUS_DEVICE_CONFIGURATION_ERROR -1
#define STATUS_INSUFFICIENT_RESOURCES -2
#define STATUS_ACCESS_VIOLATION -3
#define LVP_MMIO_MIN_BYTES sizeof(page)
#define GuardLog(...) ((void)0)
#define GuardStartSubStep(x) ((void)0)
#define LvpUvdProbe(x) ((void)0)
#define Abandon(hw) ((hw)->Level=0)
#define Teardown(hw,quiet) (++stops,(hw)->Reached=0,(hw)->Mmio=NULL)
#define RTL_NUMBER_OF(x) (sizeof(x)/sizeof(x[0]))
#define MmMapIoSpaceEx(bar,size,mode) (failMap?NULL:page)
#define ZwClose(k) ((void)(k))
void Ps4RecordEngine(BC250_DEVICE* d,ULONG s,NTSTATUS status){
    assert(d);step=s;code=status;
}
static NTSTATUS simulate(LVP_HW* hw){
    assert(hw->Mmio==page && code==STATUS_PENDING && step==hw->Reached+1);
    ++calls;
    if(failStep==8)hw->OutOfRange=1;
    return (int)step==failStep?-8:0;
}
#define LvpGmcVerify simulate
#define LvpGartEnable simulate
#define LvpIhStart simulate
#define LvpGfxStart simulate
#define LvpSdmaStart simulate
#define LvpVmStart simulate
#define LvpPagingTest simulate
#define STATUS_INVALID_DEVICE_STATE -10
#define STATUS_DATA_ERROR -11
#define STATUS_INVALID_PARAMETER -12
#define STATUS_OBJECT_NAME_NOT_FOUND -13
#define LVP_FULL_TABLE_BUILT 1
#define LVP_VALUE_STAGE L"Ps4GpuStage"
#define LVP_VALUE_ARM L"Ps4GpuStageArm"
#define LVP_VALUE_FULL_ARM L"Ps4GpuFullTableArm"
#define LVP_VALUE_TRYING L"Ps4GpuStageTrying"
#define LVP_VALUE_TRYING_ARM L"Ps4GpuStageTryingArm"
#define MAXLONG 0x7fffffffUL
static ULONG g_EntryArm,mockUnconfirmed;
static NTSTATUS g_RequestStatus,openError,readError,trying=STATUS_OBJECT_NAME_NOT_FOUND,token=STATUS_OBJECT_NAME_NOT_FOUND;
static BOOLEAN g_EntryFullTable;
static int badReadback;
#define LVP_PS4_UNCONFIRMED L"UnconfirmedStarts"
#define STATUS_GRAPHICS_INVALID_FREQUENCY -14
static ULONG g_ValidatedArm,g_PendingArm,mockLevel=8,mockToken=123;
static BOOLEAN g_EntryClear,g_FactoryPending,FactoryPrepared,Candidate,HasActive,Data,canRead=TRUE;
static struct {int origin;} AcceptedTransfer;
#define AMDGPU_TRANSFER_FRESH 1
#define Acquire() canRead
#define Release() ((void)0)
static NTSTATUS countError;
static NTSTATUS ReadRequest(BC250_DEVICE *dev,ULONG *level,ULONG *request){
    *level=mockLevel;*request=mockToken;return 0;
}
#define DriverStateOpenData(k) (*(k)=1,openError)
static BOOLEAN g_HoldRecord;
static ULONG tryLevel,tryArm,requestReceipt,installReceipt,recoverReceipt,history[6];
static int ioError,deleteError,flushN,failFlushN,mutateOnFlush;
typedef PHYSICAL_ADDRESS LARGE_INTEGER;
typedef const wchar_t *UNICODE_STRING;
#define REG_BINARY 3
#define IoOpenDeviceRegistryKey(p,r,q,k) (*(k)=2,ioError)
#define KeQuerySystemTime(now) ((now)->QuadPart=0x1122334455667788LL)
#define RtlCopyMemory memcpy
#define RtlInitUnicodeString(a,b) (*(a)=(b))
#define DeleteValue(k,n) (arm=0)
static NTSTATUS DriverStateRawNumber(const wchar_t *name,ULONG *value){
    if(!wcscmp(name,LVP_PS4_UNCONFIRMED)){*value=mockUnconfirmed;return countError;}
    if(!wcscmp(name,LVP_VALUE_TRYING)){*value=tryLevel;return trying;}
    if(!wcscmp(name,LVP_VALUE_TRYING_ARM)){*value=tryArm;return token;}
    assert(!wcscmp(name,LVP_VALUE_FULL_ARM));
    *value=badReadback?0:arm;
    return readError?readError:arm?0:STATUS_OBJECT_NAME_NOT_FOUND;
}
static NTSTATUS ReadValue(HANDLE key,const wchar_t *name,ULONG *value){
    if(key==1)return DriverStateRawNumber(name,value);
    assert(key==2);
    if(!wcscmp(name,LVP_VALUE_STAGE))*value=mockLevel;
    else if(!wcscmp(name,LVP_VALUE_ARM))*value=mockToken;
    else if(!wcscmp(name,L"Ps4GpuRecoverArm"))*value=recoverReceipt;
    else if(!wcscmp(name,L"Ps4GpuRequestArm"))*value=requestReceipt;
    else if(!wcscmp(name,L"Ps4GpuInstallArm"))*value=installReceipt;
    else return STATUS_OBJECT_NAME_NOT_FOUND;
    return 0;
}
static NTSTATUS WriteValue(HANDLE key,const wchar_t *name,ULONG value){
    assert(key==1);
    if(writeStatus)return writeStatus;
    if(!wcscmp(name,LVP_VALUE_TRYING)){tryLevel=value;trying=0;}
    else if(!wcscmp(name,LVP_VALUE_TRYING_ARM)){tryArm=value;token=0;}
    else {assert(!wcscmp(name,LVP_VALUE_FULL_ARM));arm=value;}
    return 0;
}
static NTSTATUS ZwFlushKey(HANDLE key){
    assert(key==1);
    if(mutateOnFlush==4){arm=456;mutateOnFlush=0;}
    if(mutateOnFlush==1)tryArm=987;
    if(mutateOnFlush==2)mockLevel=0;
    if(mutateOnFlush==3)installReceipt=0;
    return ++flushN==failFlushN?-22:flushStatus;
}
static NTSTATUS ZwSetValueKey(HANDLE key,UNICODE_STRING *name,int r,int t,const ULONG *data,ULONG n){
    assert(key==1 && !wcscmp(*name,L"Ps4GpuLastAttempt") && !r && t==REG_BINARY && n==24);
    assert(!trying && !token && data[2]==tryLevel && data[3]==tryArm);
    if(writeStatus)return writeStatus;
    memcpy(history,data,n);return 0;
}
static NTSTATUS ZwDeleteValueKey(HANDLE key,UNICODE_STRING *name){
    assert(flushN>0 && history[0]==0x50535201u && key==1);
    if(!wcscmp(*name,LVP_VALUE_TRYING)){
        if(deleteError==1)return -20;
        trying=STATUS_OBJECT_NAME_NOT_FOUND;
    }else{
        assert(!wcscmp(*name,LVP_VALUE_TRYING_ARM));
        if(deleteError==2)return -21;
        if(deleteError!=3)token=STATUS_OBJECT_NAME_NOT_FOUND;
    }
    return 0;
}
#include "ps4_recovery.h"
#include "engine-sequence.inc"
int main(void){
    LVP_HW hw={0}; BC250_DEVICE dev={&hw,0x99241002u}; PHYSICAL_ADDRESS bar={1};
    for(int reason=0;reason<3;++reason){
        arm=0;g_QueueAttempt=FALSE;writeStatus=reason==1?-1:0;flushStatus=reason==2?-2:0;
        assert(FullTableFollow(8,123)==0);Ps4ReportQueue(&dev);
        LiverpoolStageRun(&dev,bar,sizeof(page),TRUE);
        assert(!calls && step==9 && code==-reason);
    }
    writeStatus=flushStatus=0;arm=123;g_QueueAttempt=FALSE;
    assert(FullTableFollow(8,123)==0);Ps4ReportQueue(&dev);
    assert(step==9 && !code && LiverpoolEntryFullTable() && g_EntryArm==123);
    mockUnconfirmed=1; assert(!LiverpoolEntryFullTable());mockUnconfirmed=0;
    countError=STATUS_OBJECT_NAME_NOT_FOUND;assert(!LiverpoolEntryFullTable() && !g_EntryArm);
    countError=STATUS_DATA_ERROR;assert(!LiverpoolEntryFullTable());countError=-5;assert(!LiverpoolEntryFullTable());countError=0;
    trying=0;assert(!LiverpoolEntryFullTable());token=0;assert(!LiverpoolEntryFullTable());
    trying=STATUS_OBJECT_NAME_NOT_FOUND;assert(!LiverpoolEntryFullTable());
    arm=0; FullTableFollow(8,123);assert(!arm && g_QueueStatus==STATUS_INVALID_DEVICE_STATE);
    token=STATUS_OBJECT_NAME_NOT_FOUND;
    openError=-5; FullTableFollow(8,123); Ps4ReportQueue(&dev);assert(step==9 && code==-5 && !arm);openError=0;
    readError=-6; FullTableFollow(8,123);assert(!arm && g_QueueStatus==-6);readError=0;
    FullTableFollow(8,0);assert(!arm && g_QueueStatus==STATUS_INVALID_PARAMETER);
    // A foreign publication must survive failed validation and failed flushes.
    mutateOnFlush=4;FullTableFollow(8,123);assert(arm==456 && g_QueueStatus==STATUS_DATA_ERROR);
    arm=0;mutateOnFlush=4;flushStatus=-7;FullTableFollow(8,123);assert(arm==456 && g_QueueStatus==-7);
    mutateOnFlush=0;arm=0;flushStatus=0;
    badReadback=1;FullTableFollow(8,123);assert(arm==123 && g_QueueStatus==STATUS_DATA_ERROR);badReadback=0;arm=0;
    flushStatus=-7;FullTableFollow(8,123);assert(!arm && g_QueueStatus==-7);flushStatus=0;
    arm=123;FullTableFollow(8,125);assert(arm==123 && g_QueueStatus==STATUS_INVALID_DEVICE_STATE);
    g_RequestStatus=-8;Ps4ReportQueue(&dev);assert(step==12 && code==-8);g_RequestStatus=0;
    arm=0;readError=-5;assert(!LiverpoolEntryFullTable() && !g_EntryClear);readError=0;
    for(int reason=0;reason<7;reason++) {
        canRead=reason!=0;FactoryPrepared=reason!=1;Candidate=reason!=2;
        HasActive=reason==3;Data=reason==4;AcceptedTransfer.origin=reason==5?0:AMDGPU_TRANSFER_FRESH;
        assert(Ps4FactoryPending()==(reason==6));
    }
    for(int reason=0;reason<7;reason++) {
        arm=0;countError=STATUS_INVALID_DEVICE_STATE;
        assert(!LiverpoolEntryFullTable() && !g_EntryClear && g_FactoryPending);
        arm=reason==0?123:0;trying=reason==1?0:STATUS_OBJECT_NAME_NOT_FOUND;
        token=reason==2?0:STATUS_OBJECT_NAME_NOT_FOUND;readError=reason==3?-7:0;
        countError=reason==4?0:reason==5?-8:STATUS_OBJECT_NAME_NOT_FOUND;
        g_EntryClear=Ps4ConsumeFactoryStart();
        assert(g_EntryClear==(reason==6) && !Ps4ConsumeFactoryStart());
    }
    FactoryPrepared=Candidate=FALSE;countError=0;mockUnconfirmed=1;g_PendingArm=123;
    Ps4FinishQueue(&dev,bar,sizeof(page),TRUE,TRUE,TRUE);
    assert(!arm && g_ValidatedArm==123 && code==STATUS_PENDING && !g_EntryFullTable);
    mockUnconfirmed=0;Ps4ConfirmQueue(&dev,0);
    assert(arm==123 && !code && !g_EntryFullTable && LiverpoolEntryFullTable());
    puts("PASS pristine factory start queues once after desktop confirmation, rejects stale or unreadable state");
    arm=0;assert(!LiverpoolEntryFullTable() && g_EntryClear);
    mockUnconfirmed=1;
    for(int reason=0;reason<10;reason++){
        const ULONG expected[]={10,13,14,11,12,12,12,12,12,9};
        g_PendingArm=123;step=0;
        mockUnconfirmed=reason==4?2:1;mockLevel=reason==5?0:8;mockToken=reason==6?124:123;
        countError=reason==7?-5:0;
        if(reason==8){Ps4CancelQueue(-1);Ps4ReportQueue(&dev);g_RequestStatus=0;}
        Ps4FinishQueue(&dev,bar,reason==0?sizeof(page)-1:sizeof(page),reason!=1,reason!=2,reason!=3);
        assert(!g_PendingArm && !arm && step==expected[reason] && (reason==9?code==STATUS_PENDING:code<0));
        assert(g_ValidatedArm==(reason==9?123:0));
    }
    for(int reason=0;reason<9;reason++){
        // A new StartDevice re-reads the request, clearing any prior cancellation.
        g_RequestStatus=0;mockUnconfirmed=1;g_PendingArm=123;mockLevel=8;mockToken=123;
        Ps4FinishQueue(&dev,bar,sizeof(page),TRUE,TRUE,TRUE);
        assert(!arm && g_ValidatedArm==123 && step==9 && code==STATUS_PENDING);
        mockUnconfirmed=reason==1?1:0;mockLevel=reason==2?0:8;mockToken=reason==3?234:123;
        if(reason==4){Ps4CancelQueue(-4);Ps4ReportQueue(&dev);assert(code==-4 && step==12);}
        if(reason==5)countError=-7;
        if(reason==6)trying=0;
        if(reason==7)flushStatus=-5;
        Ps4ConfirmQueue(&dev,reason==0?-1:0);
        assert(g_ValidatedArm==0 && (reason==8?arm==123 && !code && step==9:!arm && code!=0));
        trying=STATUS_OBJECT_NAME_NOT_FOUND;countError=flushStatus=0;
        Ps4ConfirmQueue(&dev,0);assert(arm==(reason==8?123:0));
    }
    assert(LiverpoolEntryFullTable());
    puts("PASS publish only after durable confirmation, cancel, changed request, guard race and write rollback");
    puts("PASS Fat/Slim/Pro deferred queue, crash counter, cancelled or changed request, MSI, BAR, scanout and timing checks");
    puts("PASS Fat/Slim/Pro startup guard, partial and stale requests, rejected state reads and verified queue rollback");
    assert(FullTableFollow(0,123)==0 && !arm);
    for(int reason=0;reason<=14;reason++){
        // First Install may publish a request only after NewDev returns. The
        // new desktop is still being confirmed. No polling on normal presents.
        arm=0;g_FirstDisplay=TRUE;g_EntryClear=TRUE;g_EntryFullTable=FALSE;
        mockUnconfirmed=reason==0?2:1;mockLevel=mockToken=step=0;
        Ps4FinishQueue(&dev,bar,reason==1?0:sizeof(page),reason!=2,reason!=3,reason!=4);
        assert(g_FirstChecked && !g_FirstDisplay && !arm && !step);
        mockLevel=reason==5?0:8;mockToken=reason==6?0:123;
        requestReceipt=reason==7?121:123;installReceipt=reason==8?120:123;
        mockUnconfirmed=reason==9?1:0;
        if(reason==10)Ps4CancelQueue(-1);
        g_RequestStatus=0;ioError=reason==11?-1:0;trying=reason==12?0:STATUS_OBJECT_NAME_NOT_FOUND;
        Ps4ConfirmQueue(&dev,reason==13?-13:0);
        assert(!g_FirstChecked && !g_ValidatedArm && arm==(reason==14?123:0));
        if(reason<=4){const ULONG blame[]={12,10,13,14,11};assert(step==blame[reason] && code<0);}
        if(reason==14)assert(step==9 && !code && !g_EntryFullTable);
        arm=0;Ps4ConfirmQueue(&dev,0);assert(!arm);
    }
    for(int race=2;race<=3;race++){
        mockUnconfirmed=1;g_FirstDisplay=TRUE;mockLevel=0;mutateOnFlush=race;
        Ps4FinishQueue(&dev,bar,sizeof(page),TRUE,TRUE,TRUE);
        mockUnconfirmed=0;mockLevel=8;mockToken=installReceipt=requestReceipt=123;
        Ps4ConfirmQueue(&dev,0);assert(!arm && step==9 && code<0);
    }
    mutateOnFlush=0;
    puts("PASS installer cancellation and changed receipt during queue flush");
    puts("PASS first desktop late install receipt, 14 refusal paths, one-shot confirmation and no automatic activation");
    for(int reason=0;reason<=26;reason++){
        memset(history,0,sizeof(history));
        tryLevel=reason==0?0:reason==1?9:reason==2?0x208:reason==26?0x108:7;
        trying=reason==3?STATUS_OBJECT_NAME_NOT_FOUND:0;token=reason==4?-6:0;
        tryArm=reason==5?0:reason==6?0x80000000ul:123;
        mockUnconfirmed=0;step=0;mockLevel=reason==7?8:0;mockToken=reason==8?112:123;
        recoverReceipt=reason==9?231:123;arm=reason==10?123:0;ioError=reason==11?-1:0;
        g_RecoverArm=g_RecoverLevel=0;Ps4CaptureRecovery(&dev);
        if(reason<12){assert(!g_RecoverArm);continue;}
        assert(g_RecoverArm==123 && g_RecoverLevel==tryLevel);
        if(reason==12)mockUnconfirmed=1;
        if(reason==13)mockLevel=8;
        if(reason==14)arm=100;
        if(reason==15)tryLevel=6;
        if(reason==16)tryArm=111;
        if(reason==17)recoverReceipt=321;
        writeStatus=reason==18?-7:0;flushN=0;failFlushN=reason==19?1:reason==20?2:0;
        deleteError=reason==21?1:reason==22?2:reason==23?3:0;mutateOnFlush=reason==24;
        Ps4ConfirmQueue(&dev,reason==25?-25:0);
        assert(step==15 && !g_RecoverArm && !calls && (code==0)==(reason==26));
        if(reason!=26)assert(!trying && !token);
        else assert(trying==STATUS_OBJECT_NAME_NOT_FOUND && token==STATUS_OBJECT_NAME_NOT_FOUND &&
            history[1]==dev.PciId && history[2]==0x108 && history[3]==123 &&
            history[4]==0x55667788u && history[5]==0x11223344u && flushN==2);
        step=0;Ps4ConfirmQueue(&dev,0);assert(!step);
    }
    puts("PASS explicit Stage 0 archive, missing, changed or invalid records, write, flush and delete failures, rollback");
    assert(LvpEntryFullTable(1,123,0,0) && !LvpEntryFullTable(1,123,1,123));
    hw.Level=7;LiverpoolStageRun(&dev,bar,3,TRUE);assert(!hw.Level && step==10 && code==-1 && !calls);
    hw.Level=7;failMap=1;LiverpoolStageRun(&dev,bar,sizeof(page),TRUE);
    assert(!hw.Level && step==10 && code==-2 && !calls);failMap=0;
    for(failStep=0;failStep<=8;++failStep){
        memset(&hw,0,sizeof(hw));hw.Level=7;calls=stops=0;
        LiverpoolStageRun(&dev,bar,sizeof(page),TRUE);
        if(!failStep)assert(hw.Reached==7 && step==7 && code==0 && calls==7 && !stops);
        else {
            assert(stops==1 && !hw.Level && !hw.Reached && !hw.Mmio);
            assert((int)step==calls && calls==(failStep==8?1:failStep));
            assert(code==(failStep==8?-3:-8));
        }
    }
    puts("PASS stage queue, failed write and flush, crash guard, BAR failures, seven stage failures and unwind");
    return 0;
}
