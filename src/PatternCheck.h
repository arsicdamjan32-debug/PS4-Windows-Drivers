// SPDX-License-Identifier: MIT
#pragma once
#include <stddef.h>
#include <stdint.h>

namespace LiverpoolPattern {
struct Result {
    bool layoutValid{};
    uint64_t pixels{},mismatches{};
    unsigned firstX{},firstY{},lastY{},badRows{};
    unsigned expected[4]{},actual[4]{};
    bool passed() const {return layoutValid && mismatches==0;}
};
// Match native/pattern.hlsl exactly. All visible RGBA channels are compared.
// Padding is outside the rendered image and is never inspected. Validate the
// final visible row before dereferencing memory, including size_t overflow.
// Comparison uses constant stack storage and scans every pixel after a fault.
inline Result Check(const void* memory,size_t bytes,unsigned width,unsigned height,size_t pitch,bool inverse){
    Result result{};
    if(!memory || !width || !height || size_t(width)>SIZE_MAX/4)return result;
    const size_t rowBytes=size_t(width)*4;
    if(pitch<rowBytes || bytes<rowBytes || (height>1 && pitch>(bytes-rowBytes)/(height-1)))return result;
    result.layoutValid=true;
    result.pixels=uint64_t(width)*height;
    const unsigned mask=inverse?255:0;
    for(unsigned y=0;y<height;++y){
        const auto* row=static_cast<const unsigned char*>(memory)+size_t(y)*pitch;
        bool badRow=false;
        for(unsigned x=0;x<width;++x){
            const auto* pixel=row+size_t(x)*4;
            const unsigned expected[]={(x&255)^mask,(y&255)^mask,((x>>8)|((y>>8)<<3))^165^mask,255};
            if(pixel[0]==expected[0] && pixel[1]==expected[1] && pixel[2]==expected[2] && pixel[3]==expected[3])continue;
            if(result.mismatches==0){
                result.firstX=x;result.firstY=y;
                for(unsigned channel=0;channel<4;++channel){
                    result.expected[channel]=expected[channel];result.actual[channel]=pixel[channel];
                }
            }
            ++result.mismatches;
            result.lastY=y;badRow=true;
        }
        if(badRow)++result.badRows;
    }
    return result;
}
}
