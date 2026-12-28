// Host-only packet interpreter. No kernel, registry, device or firmware access.
#include <assert.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>
#include <limits.h>
#include "gladius_packets.h"
typedef unsigned int ULONG;
typedef unsigned char UCHAR,BOOLEAN;
typedef unsigned long long ULONGLONG;
typedef long long LONGLONG;
typedef int LONG,EX_PUSH_LOCK,HANDLE,UNICODE_STRING;
typedef size_t SIZE_T,ULONG_PTR;
typedef void* PVOID;
typedef struct {long long QuadPart;} PHYSICAL_ADDRESS,LARGE_INTEGER;
typedef struct {ULONG Type,DataLength;UCHAR Data[4];} KEY_VALUE_PARTIAL_INFORMATION;
typedef struct {int left,top,right,bottom;} RECT;
typedef struct {struct {int x,y;} SourcePoint;RECT DestRect;} MOVE;
typedef struct {UCHAR* pSource;int Pitch;ULONG NumMoves,NumDirtyRects;MOVE* pMoves;RECT* pDirtyRect;} DXGKARG_PRESENT_DISPLAYONLY;
typedef struct {ULONG PciId,FullWddm,PhysicalDeviceObject;struct {PHYSICAL_ADDRESS PhysicAddress;ULONG Width,Height,Pitch;} Post;UCHAR* Framebuffer; ULONG FramebufferCacheProtect,FramebufferLength;} BC250_DEVICE;
typedef struct _LVP_HW LVP_HW;
typedef struct _RING {volatile ULONG* Data;ULONG Dwords,AlignMask,Nop,Lock,Wptr;void (*SetWptr)(LVP_HW*,struct _RING*);ULONG (*GetRptr)(LVP_HW*,struct _RING*);} LVP_RING;
struct _LVP_HW {BC250_DEVICE* Device;ULONG MmioBytes,OutOfRange,WritesRefused,FwLoaded;volatile UCHAR* Mmio;LVP_RING Sdma[1];struct {struct {ULONG Words;} Info;} Fw[1];};
#define TRUE 1
#define FALSE 0
#define PASSIVE_LEVEL 0
#define LVP_FW_SDMA 0
#define NT_SUCCESS(s) ((s)>=0)
#define REG_DWORD 4
#define _In_
#define RtlCopyMemory memcpy
#define PAGE_WRITECOMBINE 1024
#include "ps4_pixels.h"
#define RtlZeroMemory(p,n) memset(p,0,n)
#define KeEnterCriticalRegion()
#define KeLeaveCriticalRegion()
#define KeInitializeSpinLock(x)
#define KeMemoryBarrier()
#define RtlInitUnicodeString(p,n) (*(p)=1)
#define KeQuerySystemTime(p) ((p)->QuadPart=134112000000000000LL)
#define IoOpenDeviceRegistryKey(a,b,c,k) (*(k)=1,0)
#define ZwQueryValueKey(k,n,t,v,size,b) query(v)
#define ZwDeleteValueKey(k,n) (request=0,0)
#define ZwFlushKey(k) flush
#define ZwSetValueKey(k,n,o,t,p,b) memcpy(record,p,b)
#define ZwClose(k) ((void)(k))
#define KeGetCurrentIrql() 0
// A coarse tick exceeds the fence budget. The precise source may also stall.
#define KeQueryInterruptTime() (ticks & ~0x3ffffull)
#define KeQueryInterruptTimePrecise(q) (*(q)=0, frozen ? 0 : ticks)
#define KeStallExecutionProcessor(n) do { ticks+=(n)*10; assert(ticks-stallStart<=50000ull); } while (0)
#define InterlockedExchange(a,v) (*(a)=(v))
#define InterlockedCompareExchange(a,v,c) (*(a))
#define InterlockedIncrement(a) (++*(a))
#define InterlockedDecrement(a) (--*(a))
#define KeDelayExecutionThread(mode,alertable,interval) assert(0 && (interval))
#define ExAcquirePushLockExclusive(p) assert(!(*(p))++)
#define ExReleasePushLockExclusive(p) assert((*(p))--==1)
#define LvpUcodeLoad(h) ((h)->Fw[0].Info.Words=1050,(h)->FwLoaded=!badfw,badfw?-1:0)
#define LvpUcodeFree(h) ((h)->FwLoaded=0)
#define LvpUcodeWrite(h,f,a,d) assert(!request && !flush && !badfw)
#define LvpRingReset(r) ((r)->Wptr=0)
#define MmMapIoSpaceEx(a,n,p) map((a).QuadPart,n)
#define MmUnmapIoSpace(p,n) (--mapped)
#define Ps4CheckRamRange(a,n) (badmem?-1:0)
#define SCREEN_WORDS (2048*1080)
#define TAIL_MC (GL_SCREEN+(256ull<<20)-GL_TAIL)
static ULONG regs[0xE000/4],tail[GL_TAIL/4],screen[SCREEN_WORDS],source[SCREEN_WORDS];
static ULONG request,record[6],writes,submitted;
static int flush,mapped,badfw,badmem,timeout,corrupt,refuse;
static ULONGLONG ticks,stallStart;
static int frozen;
static int query(KEY_VALUE_PARTIAL_INFORMATION* info){
    info->Type=REG_DWORD;info->DataLength=4;memcpy(info->Data,&request,4);return 0;
}
static void* map(ULONGLONG addr,ULONG n){
    ++mapped; if(n==GL_TAIL){assert(addr==0x10f000000ull);return tail;}
    assert(n==sizeof(regs) && addr==0xc0000000);return regs;
}
static ULONG LvpRead(LVP_HW* h,ULONG r){assert(h->Mmio && r<sizeof(regs)/4);return regs[r];}
static void LvpWrite(LVP_HW* h,ULONG r,ULONG val){
    assert(h->Mmio && !request && !flush && r>=0x3400 && r<0x3500);++writes;regs[r]=val;
}
static ULONG* address(ULONG lo,ULONG hi,ULONG words){
    ULONGLONG a=((ULONGLONG)hi<<32)|lo;assert((a&3)==0 && a>=GL_SCREEN);
    if(a>=TAIL_MC){assert(a+4ull*words<=TAIL_MC+GL_TAIL && a>=TAIL_MC+GL_FENCE);return tail+(a-TAIL_MC)/4;}
    assert(record[1]==6 && a+4ull*words<=GL_SCREEN+sizeof(screen));return screen+(a-GL_SCREEN)/4;
}
static int LvpRingSubmit(LVP_HW* h,LVP_RING* r,ULONG* p,ULONG count){
    assert(r->Data==tail && count<=GL_PACKET && count>=4 && !regs[LVP_mmSDMA0_F32_CNTL]);
    if(refuse)return 0;
    ++submitted;if(timeout && --timeout==0)return 1;
    while(count>4){
        if(p[0]==0x40000401u){
            assert(count>=17 && !p[3] && !p[8] && p[12]==1);
            ULONG w=p[11]&0xffff,hgt=p[11]>>16,sp=1+(p[4]>>16),dp=1+(p[9]>>16);
            assert(w && hgt && sp>=w && dp>=w);
            ULONG* a=address(p[1],p[2],(hgt-1)*sp+w);ULONG* b=address(p[6],p[7],(hgt-1)*dp+w);
            for(ULONG y=0;y<hgt;y++)memcpy(b+y*dp,a+y*sp,w*4);
            if(corrupt)b[0]^=1;p+=13;count-=13;
        }else{
            assert(p[0]==0x8000000bu && count>=9 && p[4]<=LVP_SDMA_COPY_MAX_BYTES && !(p[4]&3));
            ULONG* dst=address(p[1],p[2],p[4]/4);for(ULONG i=0;i<p[4]/4;i++)dst[i]=p[3];
            p+=5;count-=5;
        }
    }
    assert(count==4 && p[0]==5 && address(p[1],p[2],1)==tail+GL_FENCE/4);
    tail[GL_FENCE/4]=p[3];return 1;
}
#define GL_IMPLEMENTATION
#include "gladius_sdma.h"
#include "ps4_start.h"
PS4_DISPLAY_STATS Ps4DisplayStats;
#include "pro-copy.inc"

int main(void){
    PHYSICAL_ADDRESS bar={0xc0000000};
    BC250_DEVICE d={0x99241002,0,1,{{0x100000000ll},1920,1080,7680},(UCHAR*)screen};
    d.FramebufferLength=sizeof(screen);
    RECT dirty={0,0,1920,1080};MOVE move={{0,0},{0,0,1,1}};
    DXGKARG_PRESENT_DISPLAYONLY p={(UCHAR*)source,7680,0,1,&move,&dirty};
    regs[LVP_mmMC_VM_FB_LOCATION]=0xf0f0f00;regs[LVP_mmMC_VM_FB_OFFSET]=0x400;
    regs[LVP_mmCONFIG_MEMSIZE]=256;regs[LVP_mmSDMA0_F32_CNTL]=1;
    for(int k=0;k<10;k++){
        request=k==0?0:GL_REQUEST;flush=k==1?-1:0;badfw=k==2;badmem=k==3;
        regs[LVP_mmVM_CONTEXT0_CNTL]=k==4;d.PciId=k==5?0x99231002u:0x99241002u;
        regs[LVP_mmSDMA0_GFX_RB_CNTL]=k==6;
        regs[LVP_mmSDMA0_F32_CNTL]=k==7?0:1;
        GlBegin(&d,bar,k==8?0x8000:0xe000,k!=9);
        assert(!Gl.Running && !writes && !submitted && !mapped);GlStop(&d);
    }
    corrupt=1;request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);
    assert(record[1]==5 && !Gl.Running && !mapped && regs[LVP_mmSDMA0_F32_CNTL]);GlStop(&d);
    stallStart=ticks;corrupt=0;timeout=1;request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);
    assert(ticks-stallStart==50000ull);
    assert(record[1]==5 && !Gl.Running && !mapped && !GlUnsafe());GlStop(&d);
    request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);
    assert(!request && record[1]==5 && !Gl.Running && !mapped && CopyUpdates(&d,&p));
    GlStop(&d);GlOutstanding=0; // New image for independent scenarios.
    GL_MOVE plan;
    assert(!GlPlan(&plan,INT_MAX,0,0,0,1920,1080,1920));
    assert(!GlPlan(&plan,0,INT_MIN,0,0,1920,1080,1920));
    assert(!GlPlan(&plan,0,0,INT_MIN,1,INT_MAX,1080,1920));
    for(int t=0;t<2;t++){
        unsigned pitch=t?2048:1920;p.Pitch=d.Post.Pitch=pitch*4;
        request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);
        assert(!request && Gl.Running && record[1]==6 && mapped==2 && !Gl.Valid);
        memset(screen,0x55,sizeof(screen));memset(source,0x55,sizeof(source));
        for(int y=0;y<1080;y++)for(int x=0;x<1920;x++)source[y*pitch+x]=0x11223344;
        p.NumMoves=0;p.NumDirtyRects=1;CopyUpdates(&d,&p);
        assert(Gl.Valid && Gl.Fills==(t?0:1) && !memcmp(screen,source,sizeof(screen)));
        for(int y=0;y<1080;y++)for(int x=0;x<1920;x++)source[y*pitch+x]=y*2048+x;
        CopyUpdates(&d,&p);assert(!memcmp(screen,source,sizeof(screen)));
        p.NumMoves=1;p.NumDirtyRects=0;
        for(int j=0;j<64;j++){
            int sx=j*17%400,sy=j*19%350,dx=(sx+85)%400,dy=(sy+125)%350,w=1200+j,h=501+j;
            move=(MOVE){{sx,sy},{dx,dy,dx+w,dy+h}};
            for(int y=0;y<h;y++)memcpy(source+(dy+y)*pitch+dx,screen+(sy+y)*pitch+sx,w*4);
            CopyUpdates(&d,&p);assert(Gl.Moves==(ULONG)j+1 && !memcmp(screen,source,sizeof(screen)));
        }
        GlConfirmed();assert(record[2]==64);
        GlInvalidate();CopyUpdates(&d,&p);assert(Gl.Moves==64);GlFullFrame();
        MOVE overlap=move;
        for(int j=0;j<4;j++){
            int sx=j==0?512:0,sy=j==1?512:0,dx=j==2?512:0,dy=j==3?512:0;
            move=(MOVE){{sx,sy},{dx,dy,dx+512,dy+512}};
            for(int y=0;y<512;y++)memcpy(source+(dy+y)*pitch+dx,screen+(sy+y)*pitch+sx,512*4);
            ULONG count=submitted;CopyUpdates(&d,&p);
            assert(submitted==count+1 && Gl.Moves==65u+j && !memcmp(screen,source,sizeof(screen)));
        }
        move=overlap;
        // A missing fence on either leg cannot authorize a CPU write or a
        // subsequent frame. A later exact completion permits CPU copies only.
        unsigned changed=move.DestRect.top*pitch+move.DestRect.left;
        stallStart=ticks;frozen=t;timeout=t+1;source[changed]=screen[changed]^0x7f;
        Ps4DisplayStats=(PS4_DISPLAY_STATS){0};Ps4DisplayStats.Collect=1;
        assert(!CopyUpdates(&d,&p) && !Gl.Running && record[1]==9);
        assert(!Ps4DisplayStats.Frames && !Ps4DisplayStats.Copies && !Ps4DisplayStats.Bytes);
        p.NumMoves=0;p.NumDirtyRects=1;
        assert(!CopyUpdates(&d,&p) && source[changed]!=screen[changed]);
        tail[GL_FENCE/4]=Gl.Sequence+1;
        assert(!CopyUpdates(&d,&p) && source[changed]!=screen[changed]);
        tail[GL_FENCE/4]=Gl.Sequence;
        assert(CopyUpdates(&d,&p) && !Gl.Running && !memcmp(screen,source,sizeof(screen)));
        assert(Ps4DisplayStats.Frames==1 && Ps4DisplayStats.Copies==1);
        GlStop(&d);assert(!mapped);GlBegin(&d,bar,0xe000,1);assert(!Gl.Running && !request);GlStop(&d);
    }
    p.Pitch=d.Post.Pitch=7680;memset(source,0x29,sizeof(source));
    request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);assert(Gl.Running);
    refuse=1;assert(CopyUpdates(&d,&p) && !Gl.Running && record[1]==8);
    assert(!memcmp(screen,source,1920*1080*4));refuse=0;GlStop(&d);
    request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);assert(Gl.Running);
    stallStart=ticks;frozen=0;memset(source,0x9a,sizeof(source));timeout=1;
    Ps4DisplayStats=(PS4_DISPLAY_STATS){0};Ps4DisplayStats.Collect=1;
    assert(!CopyUpdates(&d,&p) && !Gl.Running && record[1]==9 && !Gl.Valid);
    assert(!Ps4DisplayStats.Frames && !Ps4DisplayStats.Copies && screen[0]==0x29292929);
    assert(!CopyUpdates(&d,&p) && screen[0]!=source[0]);
    assert(!GlBlank(&d) && screen[0]==0x29292929);
    GlStop(&d);assert(!mapped && GlUnsafe() && !GlReaders && GlClosed);
    GlQuiesce(&d);assert(!GlReaders);
    request=GL_REQUEST;GlBegin(&d,bar,0xe000,1);
    assert(!request && record[1]==9 && !mapped && !CopyUpdates(&d,&p));
    GlStop(&d);
    puts("PASS simulated Gladius SDMA, 8 single-fence disjoint moves, 128 overlapping moves, padded and packed fills, startup guards, failed readback, both move legs, 5 ms stall cap with coarse and frozen clocks, fill timeout, refusal and late fence");
    return 0;
}
