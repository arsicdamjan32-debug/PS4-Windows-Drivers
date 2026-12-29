// SPDX-License-Identifier: MIT
#include "../src/Dx9Pixels.h"
#include <cassert>
#include <cstdio>
#include <vector>
int main(){
    using namespace LiverpoolDx9;
    constexpr size_t Pitch=Width*4u+64u;
    std::vector<unsigned char> bytes(Pitch*Height,0xCD);
    Difference diff;
    for(unsigned frame=0;frame<Frames;frame++){
        for(unsigned y=0;y<Height;y++)for(unsigned x=0;x<Width;x++){
            const uint32_t color=x>=64 && x<256 && y>=40 && y<140?Foreground(frame):Background;
            auto* p=bytes.data()+Pitch*y+x*4u;p[0]=color&255;p[1]=(color>>8)&255;p[2]=(color>>16)&255;
        }
        assert(VerifyPixels(bytes.data(),bytes.size(),Pitch,frame,diff));
        bytes[Pitch*55+99*4u]^=1;
        assert(!VerifyPixels(bytes.data(),bytes.size(),Pitch,frame,diff) && diff.X==99 && diff.Y==55);
        bytes[Pitch*55+99*4u]^=1;
        assert(!VerifyPixels(bytes.data(),bytes.size(),Pitch,frame^1u,diff));
    }
    assert(!VerifyPixels(nullptr,bytes.size(),Pitch,0,diff));
    assert(!VerifyPixels(bytes.data(),bytes.size()-1,Pitch,0,diff));
    assert(!VerifyPixels(bytes.data(),bytes.size(),Width*4u-1,0,diff));
    assert(!VerifyPixels(bytes.data(),bytes.size(),SIZE_MAX,0,diff));
    assert(!VerifyPixels(bytes.data(),bytes.size(),Pitch,Frames,diff));
    std::puts("PASS D3D9 pixel readback, padded rows, changed frames, mismatch coordinates and bounds");
}
