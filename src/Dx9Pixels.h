// SPDX-License-Identifier: MIT
#pragma once
#include <stddef.h>
#include <stdint.h>

// Match the fixed-function rectangle in Dx9Probe.h. X8R8G8B8's unused high
// byte is ignored. Row padding is never treated as an image pixel.
namespace LiverpoolDx9 {
constexpr unsigned Width=320,Height=180,Frames=4;
constexpr uint32_t Background=0x00123456u;
inline uint32_t Foreground(unsigned frame){return (frame&1)?0x00E04020u:0x002080D0u;}
struct Difference {unsigned X{},Y{};uint32_t Expected{},Actual{};};
inline bool VerifyPixels(const void* input,size_t bytes,size_t pitch,unsigned frame,Difference& difference){
    if(!input || frame>=Frames || pitch<Width*4u || pitch>SIZE_MAX/Height || bytes<pitch*Height)return false;
    const auto* data=static_cast<const unsigned char*>(input);
    for(unsigned y=0;y<Height;y++)for(unsigned x=0;x<Width;x++){
        const auto* p=data+pitch*y+x*4u;
        const uint32_t actual=uint32_t(p[0])|(uint32_t(p[1])<<8)|(uint32_t(p[2])<<16);
        const uint32_t expected=x>=64 && x<256 && y>=40 && y<140?Foreground(frame):Background;
        if(actual!=expected){difference={x,y,expected,actual};return false;}
    }
    return true;
}
}
