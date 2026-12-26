"""Host test of the exact generated Pro CopyRect and shared selection predicates."""
from pathlib import Path
import subprocess as sp
root=Path(__file__).resolve().parents[1]
b=root/'build'
s=(b/'pro/source/display.c').read_text()
copy=s[s.index('static void CopyRect('):s.index('NTSTATUS Bc250PresentDisplayOnly(')]
program=r'''
#include <assert.h>
#include <string.h>
#include <stdio.h>
#include "ps4_model.h"
#define _In_
#define RtlCopyMemory memcpy
typedef unsigned char UCHAR;
typedef int LONG;
typedef unsigned int ULONG;
typedef size_t SIZE_T;
typedef struct {LONG left,top,right,bottom;} RECT;
typedef struct {struct {ULONG Width,Height,Pitch;} Post; UCHAR* Framebuffer;} BC250_DEVICE;
typedef struct {const UCHAR* pSource; int Pitch;} DXGKARG_PRESENT_DISPLAYONLY;
''' +copy+ r'''
int main(void){
    assert(Ps4Liverpool(0x99201002) && Ps4Liverpool(0x99221002) && Ps4Liverpool(0x99231002));
    assert(!Ps4Liverpool(0x99241002) && !Ps4Liverpool(0x99231003) && !Ps4Liverpool(0x99211002));
    assert(Ps4GopSurface(0x0f7f0f00,0x400,0xf00000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0eff0f00,0x400,0xf00000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x401,0xf00000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x400,0xf01000000ULL,2,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x400,0xf00000000ULL,3,1920,1920,1080));
    assert(!Ps4GopSurface(0x0f7f0f00,0x400,0xf00000000ULL,2,1919,1920,1080));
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
    printf("PASS model and scanout guards, %d Pro rectangle cases\n",ran);
    return 0;
}
'''
(b/'model-tests.c').write_text(program)
clang=b/'llvm-mingw-20261215-ucrt-x86_64/bin/clang.exe'
sp.run([clang,'-std=c11','-O2','-I../native','-Ibase/driver/kmd','model-tests.c','-o','model-tests.exe'],cwd=b,check=True)
sp.run([b/'model-tests.exe'],check=True)
