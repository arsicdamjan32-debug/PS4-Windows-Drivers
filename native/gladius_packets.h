// SPDX-License-Identifier: MIT
#pragma once
#include "ps4_model.h"
// SDMA0 can only receive packets built here. VMID 0 physical addresses, no IBs.
#define GL_SCREEN 0xf00000000ULL
#define GL_TAIL 0x1000000u
#define GL_SCRATCH 0x100000u
#define GL_FENCE 0x41000u
#define GL_RING 0x40000u
#define GL_MIN_PIXELS 65536u
#define GL_CHUNK 0x100000u
#define GL_PACKET 48u
#define GL_REQUEST 0x99240301u

typedef struct _GL_MOVE {
    unsigned long long Src, Dst;
    LVP_U32 Width, Height, Pitch;
} GL_MOVE;

static __inline int GlPlan(GL_MOVE* p, int sx, int sy, int left, int top, int right, int bottom, LVP_U32 pitch)
{
    if (pitch<1920 || pitch>2048 || left<0 || top<0 || right>1920 || bottom>1080 ||
        left>=right || top>=bottom || sx<0 || sy<0 || sx>1920-(right-left) || sy>1080-(bottom-top) ||
        (sx==left && sy==top) || (LVP_U32)(right-left)*(bottom-top)<GL_MIN_PIXELS) return 0;
    p->Width=right-left; p->Height=bottom-top; p->Pitch=pitch;
    p->Src=GL_SCREEN+4ull*(sy*pitch+sx);
    p->Dst=GL_SCREEN+4ull*(top*pitch+left);
    return 1;
}

static __inline LVP_U32 GlMovePacket(LVP_U32* out, const GL_MOVE* p, unsigned long long scratch, int restore)
{
    return restore ? LvpEmitSdmaCopyRect32(out,scratch,p->Width,p->Dst,p->Pitch,p->Width,p->Height) :
                     LvpEmitSdmaCopyRect32(out,p->Src,p->Pitch,scratch,p->Width,p->Width,p->Height);
}

// Only a packed, full-width band may be filled as one linear span.
static __inline LVP_U32 GlFillPacket(LVP_U32* out, int top, int bottom, LVP_U32 color)
{
    LVP_U32 n=0,remaining;
    unsigned long long dst;
    if (top<0 || bottom>1080 || top>=bottom || bottom-top<35) return 0;
    dst=GL_SCREEN+7680ull*top;
    remaining=(bottom-top)*7680u;
    while (remaining) {
        LVP_U32 take=remaining>GL_CHUNK?GL_CHUNK:remaining;
        n+=LvpEmitSdmaFill(out+n,dst,color,take);
        dst+=take;remaining-=take;
    }
    return n;
}

static __inline LVP_U32 GlFence(LVP_U32* out, unsigned long long address, LVP_U32 seq)
{
    // Poll the fence. Never submit the interrupt-generating TRAP appended by the WDDM helper.
    out[0]=LvpSdmaPacket(LVP_SDMA_OPCODE_FENCE,0,0);
    out[1]=(LVP_U32)address;out[2]=(LVP_U32)(address>>32);out[3]=seq;
    return 4;
}
