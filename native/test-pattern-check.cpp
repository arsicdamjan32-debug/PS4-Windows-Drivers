// SPDX-License-Identifier: MIT
// Pure CPU fixtures for the strict diagnostic RGBA8 readback comparison.
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <cassert>
#include <climits>
#include <cstdio>
#include <cstring>
#include "../src/PatternCheck.h"

namespace {
constexpr unsigned width=320,height=180;
constexpr size_t pitch=1536,rowBytes=width*4;
constexpr size_t required=pitch*(height-1)+rowBytes;
unsigned char image[pitch*height+1];
void fill(bool inverse,unsigned char* start=image){
    std::memset(image,0xEE,sizeof(image));
    for(unsigned y=0;y<height;++y)for(unsigned x=0;x<width;++x){
        auto pixel=start+y*pitch+x*4;
        pixel[0]=static_cast<unsigned char>((x%256)^(inverse?255:0));
        pixel[1]=static_cast<unsigned char>((y%256)^(inverse?255:0));
        pixel[2]=static_cast<unsigned char>(((x/256)|((y/256)*8))^(inverse?90:165));
        pixel[3]=255;
    }
}
LiverpoolPattern::Result compare(bool inverse=false,size_t bytes=required){
    return LiverpoolPattern::Check(image,bytes,width,height,pitch,inverse);
}
}
int main(){
    fill(false);
    auto result=compare();
    assert(result.passed() && result.pixels==57600 && !result.mismatches && !result.badRows);
    assert(image[68*pitch+48*4]==48 && image[68*pitch+48*4+1]==68 && image[68*pitch+48*4+2]==165);
    std::memcpy(image+68*pitch+48*4,"\x11\x22\x33\x44",4);
    result=compare();
    assert(result.layoutValid && !result.passed() && result.pixels==57600 && result.mismatches==1);
    assert(result.firstX==48 && result.firstY==68 && result.lastY==68 && result.badRows==1);
    assert(result.expected[0]==48 && result.expected[1]==68 && result.expected[2]==165 && result.expected[3]==255);
    assert(result.actual[0]==17 && result.actual[1]==34 && result.actual[2]==51 && result.actual[3]==68);
    image[65*pitch]=1;
    image[68*pitch+49*4+1]^=1;
    image[179*pitch+319*4+3]=0;
    result=compare();
    assert(result.mismatches==4 && result.badRows==3 && result.firstX==0 && result.firstY==65 && result.lastY==179);
    assert(result.expected[0]==0 && result.expected[1]==65 && result.expected[2]==165 && result.expected[3]==255);
    assert(result.actual[0]==1 && result.actual[1]==65 && result.actual[2]==165 && result.actual[3]==255);
    puts("PASS reported (48,68) mismatch, exact RGBA bytes, full pixel count and affected rows");

    fill(true);
    result=compare(true);
    assert(result.passed() && result.pixels==57600);
    image[68*pitch+48*4+2]=0;
    result=compare(true);
    assert(result.mismatches==1 && result.firstX==48 && result.firstY==68);
    assert(result.expected[0]==207 && result.expected[1]==187 && result.expected[2]==90 && result.expected[3]==255);
    fill(false);
    result=compare(true);
    assert(result.mismatches==57600 && result.badRows==180 && result.firstX==0 && result.firstY==0 && result.lastY==179);
    puts("PASS inverse shader pattern and stale normal frame remain strict failures");

    fill(false);
    assert(compare(false,sizeof(image)-1).passed() && compare().passed());
    assert(image[rowBytes]==0xEE && image[required]==0xEE);
    fill(false,image+1);
    assert(LiverpoolPattern::Check(image+1,required,width,height,pitch,false).passed());
    puts("PASS padded rows, omitted final padding and unaligned mapped address");

    assert(!LiverpoolPattern::Check(nullptr,required,width,height,pitch,false).layoutValid);
    assert(!LiverpoolPattern::Check(image,0,width,height,pitch,false).layoutValid);
    assert(!LiverpoolPattern::Check(image,required,0,height,pitch,false).layoutValid);
    assert(!LiverpoolPattern::Check(image,required,width,0,pitch,false).layoutValid);
    assert(!LiverpoolPattern::Check(image,required,width,height,rowBytes-1,false).layoutValid);
    result=compare(false,required-1);
    assert(!result.layoutValid && !result.passed() && !result.pixels && !result.mismatches);
    assert(!LiverpoolPattern::Check(image,SIZE_MAX,UINT_MAX,UINT_MAX,SIZE_MAX,false).layoutValid);
    assert(!LiverpoolPattern::Check(image,SIZE_MAX,1,2,SIZE_MAX,false).layoutValid);
    const unsigned char one[]={0,0,165,255};
    assert(LiverpoolPattern::Check(one,sizeof(one),1,1,SIZE_MAX,false).passed());
    puts("PASS empty, truncated and overflowing layouts rejected before comparison");
    return 0;
}
