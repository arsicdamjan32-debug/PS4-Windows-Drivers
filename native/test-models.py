"""Host test of the exact generated display update routines and shared selection predicates."""
from pathlib import Path
import subprocess as sp
root=Path(__file__).resolve().parents[1]
b=root/'build'
s=(b/'pro/source/display.c').read_text()
copy=s[s.index('static void CopyRect('):s.index('NTSTATUS Bc250PresentDisplayOnly(')]
family=(b/'family/source/display.c').read_text()
(b/'pro-copy.inc').write_text(copy)
copy=family[family.index('static void CopyRect('):family.index('NTSTATUS Bc250PresentDisplayOnly(')]
gmc=(b/'family/source/liverpool_gmc.c').read_text().split('NTSTATUS LvpGmcVerify(')[1]
assert gmc.index('Ps4Reservation(')<gmc.index('RangeIsRam(Hw->VramCpu, Hw->VramBytes)')<gmc.index('LvpUcodeLoad(Hw)')<gmc.index('LvpDirtyStartReset(Hw)')
wddm=(b/'family/source/wddm.c').read_text()
color=wddm[wddm.index('static BOOLEAN Ps4FullRow('):wddm.index('static int WddmPresentTranslate(')]
program=r'''
#include <assert.h>
#include <string.h>
#include <stdio.h>
#include "ps4_model.h"
#include "dcn_translate.h"
#define PVOID void*
#define TRUE 1
#define FALSE 0
#define _In_
static int copies;
#define RtlCopyMemory(d,s,n) (copies++,memcpy(d,s,n))
typedef unsigned char UCHAR;
typedef int LONG;
typedef unsigned int ULONG;
typedef size_t SIZE_T;
typedef struct {LONG left,top,right,bottom;} RECT;
typedef struct {struct {ULONG Width,Height,Pitch;} Post; UCHAR* Framebuffer; ULONG FramebufferCacheProtect;} BC250_DEVICE;
typedef unsigned long long ULONGLONG;
typedef unsigned char BOOLEAN;
#define PAGE_WRITECOMBINE 1024
#include "ps4_pixels.h"
#include "ps4_start.h"
PS4_DISPLAY_STATS Ps4DisplayStats;
typedef struct {RECT DestRect;} MOVE;
typedef struct {const UCHAR* pSource; int Pitch; ULONG NumMoves,NumDirtyRects; MOVE* pMoves; RECT* pDirtyRect;} DXGKARG_PRESENT_DISPLAYONLY;
''' +color+copy+ r'''
int main(void){
    {
        unsigned char a[8224],b[8224],ref[8224];
        for(int i=0;i<8224;i++)a[i]=(unsigned char)(i*37);
        for(int wc=0;wc<2;wc++)for(int s=0;s<8;s++)for(int d=0;d<8;d++)
        for(int n=0;n<=8192;n=n<260?n+1:n+4){
            memset(b,0xaa,sizeof(b));memset(ref,0xaa,sizeof(ref));memcpy(ref+d,a+s,n);
            Ps4CopyPixels(b+d,a+s,n,wc);assert(!memcmp(b,ref,sizeof(b)));
        }
        copies=0; Ps4CopyPixels(b,a,7680,1);assert(!copies && !memcmp(a,b,7680));
        copies=0;Ps4CopyPixels(b+4,a+4,7620,1);assert(!copies && !memcmp(a+4,b+4,7620));
        copies=0;Ps4CopyPixels(b+4,a,7620,1);assert(!copies && !memcmp(a,b+4,7620));
        copies=0;Ps4CopyPixels(b+4,a+4,60,1);assert(!copies && !memcmp(a+4,b+4,60));
        copies=0;Ps4CopyPixels(b,a,124,1);assert(!copies && !memcmp(a,b,124));
        puts("PASS WC, odd-pixel aligned body, unaligned and fallback rows including tail canaries");
        copies=0;assert(WddmCopyScanoutRows(b,8192,256,a,8192,256,64,32));
        assert(copies==1 && !memcmp(a,b,8192));
        memset(b,0xac,sizeof(b));copies=0;
        assert(WddmCopyScanoutRows(b,8192,256,a,8064,252,62,32) && copies==32);
        for(int y=0;y<32;y++){
            assert(!memcmp(b+y*256,a+y*252,248));
            for(int x=248;x<256;x++)assert(b[y*256+x]==0xac);
        }
        copies=0;assert(!WddmCopyScanoutRows(b,8191,256,a,8192,256,64,32));
        assert(!WddmCopyScanoutRows(b,8192,256,a,8191,256,64,32) && !copies);
        puts("PASS WDDM packed scanout in one copy, padded rows and both short buffers");
    }
    {
        unsigned char a[300],b[300],ref[300];
        for(int i=0;i<300;i++)a[i]=(unsigned char)(i*31);
        for(int swap=0;swap<2;swap++)for(int s=0;s<8;s++)for(int d=0;d<8;d++)
        for(int n=0;n<=260;n++){
            memset(b,0xaa,sizeof(b));memset(ref,0xaa,sizeof(ref));
            for(int i=0;i<(swap?(n&~3):n);i++)ref[d+i]=a[s+(swap && !(i&1)?(i^2):i)];
            WddmCopyColorRow(b+d,a+s,n,swap);assert(!memcmp(b,ref,sizeof(b)));
        }
        puts("PASS WDDM pixel channel order and row guards");
    }
    assert(Ps4FullRow(0,1920,0,1920,1920,1920,7680));
    assert(!Ps4FullRow(400,416,0,1920,1920,1920,7680));
    assert(!Ps4FullRow(0,1920,4,1920,1920,1920,7680));
    assert(!Ps4FullRow(0,1920,0,1920,1920,1920,7684));
    assert(!Ps4FullRow(0,1920,0,1920,1920,1919,7680));
    assert(!Ps4FullRow(0,-1,0,1920,1920,1920,7680));
    puts("PASS isolated partial or clipped rows and padding excluded from bulk-copy optimization");
    assert(Ps4FullTiming(1920,1080,2200,1125));
    assert(!Ps4FullTiming(1920,1080,2199,1125) && !Ps4FullTiming(1920,1080,2200,1126));
    assert(!Ps4FullTiming(1280,1080,2200,1125) && !Ps4FullTiming(1920,720,2200,1125));
    assert(Ps4Liverpool(0x99201002) && Ps4Liverpool(0x99221002) && Ps4Liverpool(0x99231002));
    {
        unsigned long masks[4]={0x3ef,0x3ef,0x3ef,0x3ef};
        for (int se=0;se<4;se++) {
            for (unsigned m=0;m<2048;++m) {
                masks[se]=m;
                int n=0;
                for(unsigned v=m;v;v>>=1)n+=v&1;
                assert(Ps4ProTopology(255,masks)==(m<1024 && n==9));
            }
            masks[se]=0x3ef;
        }
        for(unsigned rb=0;rb<256;rb++)assert(Ps4ProTopology(rb,masks)==(rb==255));
        assert(!Ps4ProTopology(255,NULL));
    }
    assert(!Ps4Liverpool(0x99241002) && !Ps4Liverpool(0x99231003) && !Ps4Liverpool(0x99211002));
    assert(Ps4GopSurface(0x0f7f0f00,0x400,0xf00000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0eff0f00,0x400,0xf00000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x401,0xf00000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x400,0xf01000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x400,0xf00000000ULL,3,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x400,0xf00000000ULL,2,1919,1920,1080));
    for(unsigned m=256;m<=4096;m*=2){
        unsigned loc=((0xf00u+m/16-1)<<16)|0xf00;
        assert(Ps4Reservation(loc,0x400,m));
        assert(!Ps4Reservation(loc,0x401,m) && !Ps4Reservation(loc+1,0x400,m));
        assert(!Ps4Reservation(loc,0x400,m/2) && !Ps4Reservation(loc,0x400,0xffffffff));
    }
    assert(!Ps4Reservation(0xf170f00,0x400,384));
    assert(!Ps4Reservation(0xf070f00,0x400,128));
    assert(!Ps4Reservation(0x10ff0f00,0x400,8192));
    assert(Ps4CompatiblePost(0x100000000ULL,1920,1080,0,7680));
    assert(Ps4CompatiblePost(0,0,0,0,7680));
    assert(!Ps4CompatiblePost(0x100001000ULL,0,0,0,7680));
    assert(!Ps4CompatiblePost(0,1920,0,8192,7680));
    assert(!Ps4CompatiblePost(0,1280,0,0,7680));
    assert(!Ps4CompatiblePost(0,0,720,0,7680));
    assert(Ps4FrameRange(0x100000000ULL,8294400));
    assert(!Ps4FrameRange(0,8294400) && !Ps4FrameRange(64,0));
    assert(!Ps4FrameRange(0x7fffffffffffffffULL,1) && !Ps4FrameRange(~0ULL,1));
    for(unsigned x=0;x<16;x++)for(unsigned y=0;y<16;y++)
    for(unsigned a=1;a<=16;a++)for(unsigned b=1;b<=16;b++)
        assert(Ps4FrameOverlap(x,a,y,b)==(x<y+b && y<x+a));
    unsigned char src[256],dst[256],expect[256];
    for(int i=0;i<256;i++) src[i]=(unsigned char)i;
    int ran=0;
    for(int sp=20;sp<=28;sp+=8)for(int dp=20;dp<=28;dp+=8)
    for(int a=-1;a<=6;a++)for(int b=-1;b<=6;b++)for(int c=-1;c<=6;c++)for(int d=-1;d<=6;d++){
        BC250_DEVICE device={{5,5,(ULONG)dp},dst};
        DXGKARG_PRESENT_DISPLAYONLY present={src,sp};RECT r={a,b,c,d};
        memset(dst,0xcc,sizeof(dst));memset(expect,0xcc,sizeof(expect));
        for(int y=0;y<5;y++)for(int x=0;x<5;x++) if(x>=a && x<c && y>=b && y<d)
            memcpy(expect+y*dp+x*4,src+y*sp+x*4,4);
        CopyRect(&device,&present,r);
        assert(!memcmp(dst,expect,sizeof(dst)));ran++;
    }
    BC250_DEVICE dev={{5,5,20},dst};
    DXGKARG_PRESENT_DISPLAYONLY p={src,20};
    PS4_BATCH pending={0};copies=0;
    for(int y=0;y<5;y++)QueueRect(&dev,&p,&pending,(RECT){0,y,5,y+1});
    FlushRects(&dev,&p,&pending);assert(copies==1 && !memcmp(dst,src,100));
    // Interleaved bands collapse into one copy even with duplicates and a late bridge.
    RECT bands[]={{0,0,5,1},{0,4,5,5},{0,1,5,2},{0,3,5,4},{0,1,5,2},{0,2,5,3}};
    p.NumDirtyRects=6;p.pDirtyRect=bands;copies=0;memset(dst,0xcc,sizeof(dst));CopyUpdates(&dev,&p);
    assert(copies==1 && !memcmp(dst,src,100));
    // Check disjoint regions. Disjoint dirty pixels must leave all gaps intact.
    RECT dots[]={{0,0,1,1},{2,0,3,1},{4,0,5,1},{0,2,1,3},{2,2,3,3},{4,2,5,3}};
    p.pDirtyRect=dots;copies=0;memset(dst,0xcc,sizeof(dst));CopyUpdates(&dev,&p);
    assert(copies==6);
    for(int i=0;i<100;i++)assert(dst[i]==((i/20==0 || i/20==2) && (i/4%5)%2==0 ? src[i]:0xcc));
    RECT dirty[40]={{0,0,1,1},{2,2,3,3},{3,1,4,2},{-1,-1,6,6}};
    MOVE moves[4]={{{0,3,3,5}},{{0,1,2,3}},{{3,0,4,1}},{{4,4,5,5}}};
    p.pMoves=moves;p.NumMoves=4;p.pDirtyRect=dirty;p.NumDirtyRects=4;
    Ps4DisplayStats.Collect=1;copies=0;memset(dst,0xcc,sizeof(dst));CopyUpdates(&dev,&p);
    assert(copies==1 && !memcmp(dst,src,100) && Ps4DisplayStats.Frames==1 && Ps4DisplayStats.Regions==8);
    assert(Ps4DisplayStats.Copies==1 && Ps4DisplayStats.Bytes==100);
    Ps4DisplayStats.Collect=0;CopyUpdates(&dev,&p);assert(Ps4DisplayStats.Frames==1 && Ps4DisplayStats.Bytes==100);
    Ps4DisplayStats.Collect=1;
    p.NumMoves=0;p.NumDirtyRects=0;copies=0;assert(!CopyUpdates(&dev,&p) && copies==0);
    { RECT outside={-7,-1,-1,1};p.NumDirtyRects=1;p.pDirtyRect=&outside;
      assert(!CopyUpdates(&dev,&p) && copies==0);
      assert(Ps4DisplayStats.Frames==1 && Ps4DisplayStats.Regions==8);
      outside=(RECT){0,0,1,1};assert(CopyUpdates(&dev,&p) && copies==1);
      assert(Ps4DisplayStats.Frames==2 && Ps4DisplayStats.Regions==9); }
    RECT sparse[16];
    for (int i=0;i<16;i++) {
        int x=2*((i%8)%3), y=2*((i%8)/3);
        sparse[i]=(RECT){x,y,x+1,y+1};
    }
    Ps4DisplayStats=(PS4_DISPLAY_STATS){0};Ps4DisplayStats.Collect=1;
    p.NumDirtyRects=16;p.pDirtyRect=sparse;CopyUpdates(&dev,&p);
    assert(Ps4DisplayStats.Copies==8 && Ps4DisplayStats.Bytes==32);
    sparse[8]=(RECT){4,4,5,5};p.NumDirtyRects=9;memset(dst,0xcc,sizeof(dst));CopyUpdates(&dev,&p);
    for(int i=0;i<100;i++)assert(dst[i]==((i/20%2==0 && (i/4%5)%2==0) ? src[i]:0xcc));
    RECT overlap[]={{0,0,5,3},{1,1,4,5}};
    p.pDirtyRect=overlap;p.NumDirtyRects=2;
    for(int pass=0;pass<2;pass++){
        Ps4DisplayStats.Bytes=0;memset(dst,0xcc,sizeof(dst));CopyUpdates(&dev,&p);
        assert(Ps4DisplayStats.Bytes==84);
        for(int i=0;i<100;i++)assert(dst[i]==((i/20<3 || ((i/4%5)>0 && (i/4%5)<4))?src[i]:0xcc));
        RECT temp=overlap[0];overlap[0]=overlap[1];overlap[1]=temp;
    }
    puts("PASS 16 sparse updates in 8 copies, eviction preserves holes, 84 bytes for 108 bytes of overlapping input");
    p.pDirtyRect=dirty;Ps4DisplayStats.Collect=0;
    unsigned seed=42;
    for(int k=0;k<32768;k++){
        dev.Post.Pitch=(k&1)?28:20;p.Pitch=(k&2)?28:20;
        memset(dst,0xdd,sizeof(dst));memset(expect,0xdd,sizeof(expect));pending=(PS4_BATCH){0};
        p.NumMoves=k%5;p.NumDirtyRects=(k/5)%41;
        for(unsigned i=0;i<p.NumMoves+p.NumDirtyRects;i++){
            int xy[4];
            for(int j=0;j<4;j++){seed=1664525u*seed+1013904223u;xy[j]=(int)(seed>>29)-1;}
            RECT r={xy[0],xy[1],xy[2],xy[3]};
            if(i<p.NumMoves)moves[i].DestRect=r;else dirty[i-p.NumMoves]=r;
            for(int y=0;y<5;y++)for(int x=0;x<5;x++) if(x>=r.left && x<r.right && y>=r.top && y<r.bottom)
                memcpy(expect+y*dev.Post.Pitch+x*4,src+y*p.Pitch+x*4,4);
        }
        CopyUpdates(&dev,&p);assert(!memcmp(dst,expect,sizeof(dst)));
    }
    printf("PASS model, VRAM and scanout guards, %d rectangle cases, 32768 batches, full redraw and interleaved bands in one copy, sparse gaps preserved, 65536 memory range pairs\n",ran);
    return 0;
}
'''
# Exercise the exact stage sequence compiled for both kernel variants.
sequence=(b/'family/source/liverpool_hw.c').read_text()
pro_sequence=(b/'pro3d/source/liverpool_hw.c').read_text()
frame=(b/'family/source/liverpool_wddm.c').read_text()
assert frame==(b/'pro3d/source/liverpool_wddm.c').read_text()
assert 'Ps4WaitForFrame(&hw->WbData[LVP_WB_SDMA1_FENCE]' in frame
assert 'if (Device->FullWddm && hw->IhSdmaTrap != traps) Ps4FrameSignal();' in sequence
assert wddm.index('KeFlushQueuedDpcs();',wddm.index('void WddmStop(')) < wddm.index('WddmLiverpoolFlipCopyDrain();')
assert 'ExWaitForRundownProtectionRelease(&g_LvpFlipReferences)' in wddm
assert wddm.count('ExAcquireRundownProtection(&g_LvpFlipReferences)')==wddm.count('ExReleaseRundownProtection(&g_LvpFlipReferences)')==1
assert 'Ps4FrameReset();' in frame and 'KeDelayExecutionThread' not in frame[frame.index('static BOOLEAN LvpFrameCopyBatch('):frame.index('// ---- page flip')]
init='ExInitializeFastMutex(&g_FrameCopyMutex);'
assert frame.count(init)==1 and 'g_FrameCopyMutexReady' not in frame
assert frame.index('NTSTATUS LiverpoolGpuStartup(')<frame.index(init)<frame.index('hw->PagingStarted = TRUE;')
assert wddm.index('status=GpuStartupInitialize(Device,startup);')<wddm.index('InterlockedExchangePointer(&Device->Wddm,wddm);')
reset='InterlockedExchange(&g_FrameCopyClosed, 0);'
assert frame.count(reset)==2 and frame.index('status = GfxLiverpoolStart(')<frame.index(init)<frame.index(reset)<frame.index('hw->PagingStarted = TRUE;')
assert 'return status;' in frame[frame.index('status = GfxLiverpoolStart('):frame.index(init)]
assert '&& count == 1 && dstPitch == alloc->Pitch &&' in wddm and 'if (mirrorPost &&' in wddm
assert 'count > 1 || Ps4FullRow' not in wddm and 'goto blitStats;' in wddm
(b/'scan-flip.inc').write_text(frame[frame.index('static volatile LONG64 g_LvpScanCard;'):frame.index('static BOOLEAN Ps4CopyRange(')])
assert frame.index('Ps4ResetFlipCache();') < frame.index('hw->PagingStarted = TRUE;')
assert 'Ps4ScanoutPath(' in wddm and 'if (path == Ps4ScanDirect' in wddm
assert 'Ps4ObservePresentation(Device);' in (b/'family/source/liverpool.c').read_text()
(b/'frame-copy.inc').write_text(frame[frame.index('static BOOLEAN Ps4CopyRange('):frame.index('// The frame copies since')])
(b/'frame-reset.inc').write_text(frame[frame.index(init):frame.index('    // Node 0:',frame.index(init))])
def extract(signature):
    pos=sequence.index(signature)
    return sequence[pos:sequence.index(chr(10)+'}',pos)+2]+chr(10)
assert sequence==pro_sequence, 'boot and stage policy diverged'
activation=(b/'pro3d/source/state_kernel.c').read_text()
assert activation==(b/'family/source/state_kernel.c').read_text()
factory=activation[activation.index('BOOLEAN Ps4FactoryPending('):activation.index('NTSTATUS DriverStateRawNumber(')]
(b/'engine-sequence.inc').write_text(factory+extract('static NTSTATUS g_QueueStatus;')+
    extract('BOOLEAN LiverpoolEntryFullTable(')+extract('static ULONG FullTableFollow(')+
    extract('static BOOLEAN Ps4ConsumeFactoryStart(')+extract('void Ps4CancelQueue(')+extract('void Ps4FinishQueue(')+extract('void Ps4ConfirmQueue(')+extract('void LiverpoolStageRun('))
assert 'FullTableFollow(requested, arm)' not in extract('void LiverpoolStagePrepare(').split('g_PendingArm = arm;')[0]
probe=(b/'pro3d/source/liverpool.c').read_text()
assert probe.index('DriverStateActivateDevice(')<probe.index('LiverpoolStagePrepare(')<probe.index('GuardCheckAndCountStart(')
assert extract('void LiverpoolStagePrepare(').index('Ps4ConsumeFactoryStart(')<extract('void LiverpoolStagePrepare(').index('g_PendingArm = arm;')
assert probe.index('GuardConfirmStartDurable();') < probe.index('Ps4ConfirmQueue(Device, confirmed);') < probe.index('Ps4RecordStart(Device, NT_SUCCESS(confirmed)')
assert 'FullTableFollow(' not in extract('void Ps4FinishQueue(')
assert probe.index('probeStatus = LiverpoolProbe(')<probe.index('Ps4FinishQueue(Device,')<probe.index('LiverpoolStageRun(Device,')
(b/'model-tests.c').write_text(program)
clang=b/'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'
sp.run([clang,'-std=c11','-O2','-I../native','-Ibase/driver/kmd','model-tests.c','base/driver/kmd/dcn_translate.c','-o','model-tests.exe'],cwd=b,check=True)
sp.run([b/'model-tests.exe'],check=True)
sp.run([clang,'-std=c11','-O2','-I.','-Ibase/driver/kmd','../native/test-engine.c','-o','test-engine.exe'],cwd=b,check=True)
sp.run([b/'test-engine.exe'],check=True)
sp.run([clang,'-std=c11','-O2','-I.','-I../native','-Ibase/driver/kmd','../native/test-frame-copy.c','-o','test-frame-copy.exe'],cwd=b,check=True)
sp.run([b/'test-frame-copy.exe'],check=True)
sp.run([clang,'-std=c11','-O2','-Wall','-Werror','-I.','-I../native','-Ibase/driver/kmd','../native/test-scanout.c','-o','test-scanout.exe'],cwd=b,check=True)
sp.run([b/'test-scanout.exe'],check=True)
sp.run([clang,'-std=c11','-O2','-Wall','-Werror','-I../native','../native/test-fence.c','-o','test-fence.exe'],cwd=b,check=True)
sp.run([b/'test-fence.exe'],check=True)
sp.run([clang,'-std=c11','-O2','-I../native','-Ibase/driver/kmd','../native/test-start.c','-o','test-start.exe'],cwd=b,check=True)
sp.run([b/'test-start.exe'],cwd=b,check=True)
sp.run([clang,'-std=c11','-O2','-I../native','../native/test-query.c','-o','test-query.exe'],cwd=b,check=True)
sp.run([b/'test-query.exe'],cwd=b,check=True)
sp.run([clang,'-std=c11','-O2','-I.','-I../native','-Ibase/driver/kmd','../native/test-gladius.c','-o','test-gladius.exe'],cwd=b,check=True)
sp.run([b/'test-gladius.exe'],cwd=b,check=True)
