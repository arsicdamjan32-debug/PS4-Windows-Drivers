// Host simulation of the actual Mesa WDDM caps decoder. No GPU access.
#include "winsys/wddm2/radv_wddm2_caps.h"
#include "common/ac_gpu_info.h"
#include "common/ac_linux_drm.h"
#include "common/amd_family.h"
#include <stdio.h>
#include <string.h>
#define CHECK(expr) do { if (!(expr)) {fprintf(stderr,"FAIL line %d: %s\n",__LINE__,#expr);return 1;} } while(0)
static int run(unsigned id,unsigned se,unsigned rb,int expect)
{
    uint32_t b[1472/4]={0},nodes=0;
    struct radeon_info info={0};
    struct drm_amdgpu_info_device d={0};
    struct drm_amdgpu_memory_info m={0};
    b[0]=0x35324342; b[1]=3; b[2]=sizeof b;
    d.device_id=id; d.family=125 /* AMDGPU_FAMILY_KV */; d.external_rev=0x61;
    d.num_shader_engines=se;d.num_shader_arrays_per_engine=1;d.num_rb_pipes=2*se;
    d.enabled_rb_pipes_mask=rb;d.num_cu_per_sh=9;d.cu_active_number=se*9;
    d.num_tcc_blocks=se*2; d.vram_type=AMDGPU_VRAM_TYPE_GDDR5;d.vram_bit_width=256;
    d.max_engine_clock=911000;d.max_memory_clock=1700000;d.gpu_counter_freq=100000;
    d.num_hw_gfx_contexts=8;d.num_shader_visible_vgprs=256;
    d.virtual_address_offset=0x200000000ull;d.virtual_address_max=1ull<<40;
    d.virtual_address_alignment=4096;d.gart_page_size=4096;
    for(unsigned s=0;s<se;s++) d.cu_bitmap[s][0]=d.cu_ao_bitmap[s][0]=0x3ef;
    memcpy(b+4,&d,sizeof d);
    b[464/4]=b[496/4]=b[528/4]=1u<<30;
    b[960/4]=7; b[1008/4]=se==4?0x12012003:0x12011003;
    b[1016/4+14]=0x02400310; b[1272/4]=3;b[1272/4+1]=57;b[1408/4]=1;
    for(unsigned n=0;n<3;n++) {
        unsigned off=(560+40*n)/4; b[off]=n<2?7:2;b[off+1]=n<2;
        b[off+4]=b[off+5]=32; b[off+6]=1;b[964/4+n]=1;
    }
    if (expect) {
        /* Guard the exact private data ABI, before Mesa derives scratch sizes,
           raster state or a queue table. Mutations are independent. */
        uint32_t bad[sizeof(b)/4];
        struct drm_amdgpu_info_device broken;
        for (unsigned size=0; size<sizeof(b); ++size)
            CHECK(!radv_wddm2_caps_parse((uint8_t*)b,size,false,&info,&d,&m,&nodes));
        for (unsigned n=0;n<22;n++) {
            memcpy(bad,b,sizeof bad);
            memcpy(&broken,b+4,sizeof broken);
            switch(n) {
            case 0: bad[1]++;break;
            case 1: bad[2]++;break;
            case 2: bad[1408/4]=0;break;
            case 3: bad[1408/4]=5;break;
            case 4: bad[960/4]=0;break;
            case 5: bad[560/4+6]=0;break;
            case 6: bad[1008/4]^=0x3000;break;
            case 7: broken.num_tcc_blocks=0;break;
            case 8: broken.family=0;break;
            case 9: broken.cu_ao_bitmap[0][0]^=1;break;
            case 10: broken.cu_active_number--;break;
            case 11: broken.cu_ao_bitmap[0][1]=broken.cu_bitmap[0][1]=1;break;
            case 12: broken.cu_ao_bitmap[0][0]=broken.cu_bitmap[0][0]=0;break;
            case 13: broken.cu_ao_bitmap[0][0]=broken.cu_bitmap[0][0]=0x7ee;break;
            case 14: broken.num_shader_arrays_per_engine=2;break;
            case 15: broken.num_cu_per_sh=11;break;
            case 16: broken.device_id=0x9999;break;
            case 17: broken.enabled_rb_pipes_mask=1u<<16;break;
            case 18: broken.num_shader_engines=UINT32_MAX;break;
            case 19: bad[964/4]=0;break;
            case 20: bad[560/4]=10;break;
            case 21: bad[0]^=1;break;
            }
            memcpy(bad+4,&broken,sizeof broken);
            memset(&info,0,sizeof info);
            CHECK(!radv_wddm2_caps_parse((uint8_t*)bad,sizeof bad,false,&info,&d,&m,&nodes));
        }
        memset(&info,0,sizeof info);
    }
    int ok=radv_wddm2_caps_parse((uint8_t*)b,sizeof b,false,&info,&d,&m,&nodes);
    CHECK(ok==expect);
    if(!expect)return 0;
    CHECK(info.pci_id==id && info.gfx_level==GFX7 && info.max_se==se && info.num_cu==9*se);
    CHECK(info.pa_sc_raster_config==0x2a00161a && info.pa_sc_raster_config_1==(se==4?0x2e:0));
    CHECK(nodes==1 && info.ip[AMD_IP_GFX].num_queues==1 && info.ip[AMD_IP_COMPUTE].num_queues==0);
    CHECK(!info.ip[AMD_IP_SDMA].num_queues && info.spi_cu_en==~0u);
    printf("PASS RADV PCI %04x, %u SE, %u CU, GFX7, raster %08x/%08x\n",id,se,info.num_cu,info.pa_sc_raster_config,info.pa_sc_raster_config_1);
    return 0;
}
int main(void){return run(0x9924,4,255,1)||run(0x9924,2,15,0)||run(0x9924,4,127,0)||
                       run(0x9923,2,15,1)||run(0x9922,2,15,1)||run(0x9920,2,15,1);}
