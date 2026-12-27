// SPDX-License-Identifier: MIT
// Exercise the exact Win32 WSI implementation with a synthetic GPU address and
// a fake bridge. The GDI fallback writes into a real offscreen DIB.
#include "wsi_common_win32.cpp"

#define CHECK(expr) do { if (!(expr)) { fprintf(stderr,"WSI check failed at line %d: %s\n",__LINE__,#expr); return 1; } } while (0)

static unsigned maps;
static unsigned char mapped[32];
static VKAPI_ATTR VkResult VKAPI_CALL map_fake(VkDevice, VkDeviceMemory memory, VkDeviceSize offset,
                                              VkDeviceSize size, VkMemoryMapFlags flags, void **data)
{
   ++maps;
   if (memory != (VkDeviceMemory)(uintptr_t)0x2000 || offset || size != VK_WHOLE_SIZE || flags)
      return VK_ERROR_MEMORY_MAP_FAILED;
   *data = mapped;
   return VK_SUCCESS;
}

static int release_test()
{
   auto *chain = (wsi_win32_swapchain *)calloc(1, sizeof(wsi_win32_swapchain) + 3 * sizeof(wsi_win32_image));
   CHECK(chain);
   chain->base.image_count = 3;
   CHECK(mtx_init(&chain->acquire_mutex, mtx_plain) == thrd_success);
   CHECK(u_cnd_monotonic_init(&chain->acquire_cond) == thrd_success);
   const uint32_t valid[] = {0,1,2}, bad[] = {0,3}, dupe[] = {1,1};
   uint32_t index = 0;
   VkAcquireNextImageInfoKHR acq{};
   for (unsigned n = 0; n < 10000; n++) {
      for (unsigned i = 0; i < 3; i++) {
         CHECK(wsi_win32_acquire_idle_cpu_image(chain, &acq, &index) == VK_SUCCESS);
         CHECK(index == i);
      }
      CHECK(wsi_win32_acquire_idle_cpu_image(chain, &acq, &index) == VK_NOT_READY);
      CHECK(wsi_win32_release_images(&chain->base, 2, bad) == VK_ERROR_OUT_OF_DATE_KHR);
      CHECK(wsi_win32_release_images(&chain->base, 2, dupe) == VK_ERROR_OUT_OF_DATE_KHR);
      CHECK(wsi_win32_release_images(&chain->base, 3, valid) == VK_SUCCESS);
   }
   CHECK(wsi_win32_acquire_idle_cpu_image(chain, &acq, &index) == VK_SUCCESS);
   CHECK(wsi_win32_complete_present(chain,1,VK_ERROR_DEVICE_LOST,&chain->images[index]) == VK_ERROR_DEVICE_LOST);
   CHECK(wsi_win32_release_images(&chain->base, 1, &index) == VK_ERROR_DEVICE_LOST);
   CHECK(chain->images[index].state == WSI_IMAGE_DRAWING);
   CHECK(wsi_win32_acquire_idle_cpu_image(chain, &acq, &index) == VK_ERROR_DEVICE_LOST);
   u_cnd_monotonic_destroy(&chain->acquire_cond);
   mtx_destroy(&chain->acquire_mutex);
   free(chain);
   return 0;
}

static unsigned calls;
static long result;
static uint64_t address;
static unsigned seen_format, seen_sync;

static long bridge(void *, unsigned long long va, unsigned, unsigned, unsigned, unsigned format, unsigned sync)
{
   ++calls;
   address = va;
   seen_format = format;
   seen_sync = sync;
   return result;
}

int main()
{
   CHECK(!release_test());
   CHECK(wsi_win32_period(nullptr)==0 && wsi_win32_period("")==0);
   const char* invalid[]={"0","1","23","241","060","-60","+60","60a","60 ","6000","99999999999999"};
   for(auto text:invalid)CHECK(!wsi_win32_period(text));
   for(unsigned fps=24;fps<=240;fps++){
      char text[8];snprintf(text,sizeof(text),"%u",fps);
      uint32_t period=wsi_win32_period(text);
      CHECK(period==(1000000u+fps/2)/fps);
      CHECK(!wsi_win32_remaining_us(0,999,period) && !wsi_win32_remaining_us(999,1,period));
      CHECK(!wsi_win32_remaining_us(1,1+period,period));
      for(unsigned delay=0;delay<period;delay+=37)
         CHECK(wsi_win32_remaining_us(800,800+delay,period)==period-delay);
   }
   puts("PASS per-swapchain pacing from 24 to 240 FPS, invalid input, slow frames and clock resets");
   wsi_device dev{};
   dev.MapMemory = map_fake;
   dev.win32.get_memory_va = [](VkDevice, VkDeviceMemory mem) { return (uint64_t)(uintptr_t)mem; };
   wsi_win32 wsi{};
   wsi.wsi = &dev;
   wsi_win32_swapchain a{}, b{};
   a.wsi = b.wsi = &wsi;
   a.extent = b.extent = {2,2};
   a.format = VK_FORMAT_B8G8R8A8_UNORM;
   b.format = VK_FORMAT_R8G8B8A8_SRGB;
   wsi_win32_image image{};
   image.base.row_pitches[0] = 12;
   image.base.memory = (VkDeviceMemory)(uintptr_t)0x1000;
   image.base.blit.memory = (VkDeviceMemory)(uintptr_t)0x2000;
   uint32_t count = 0;
   VkPresentModeKHR modes[2]{};
   CHECK(wsi_win32_surface_get_present_modes(nullptr,&dev,&count,nullptr) == VK_SUCCESS && count == 2);
   count = 1;
   CHECK(wsi_win32_surface_get_present_modes(nullptr,&dev,&count,modes) == VK_INCOMPLETE && count == 1);
   count = 2;
   CHECK(wsi_win32_surface_get_present_modes(nullptr,&dev,&count,modes) == VK_SUCCESS);
   CHECK(modes[0] == VK_PRESENT_MODE_FIFO_KHR && modes[1] == VK_PRESENT_MODE_IMMEDIATE_KHR);
   image.base.sizes[0] = 19;
   CHECK(!wsi_win32_linear_fits(&a,&image));
   image.base.sizes[0] = 20;
   CHECK(wsi_win32_linear_fits(&a,&image));
   a.extent.width = 0x40000001;
   CHECK(!wsi_win32_linear_fits(&a,&image));
   a.extent.width = 2;
   image.base.offsets[0] = 1;
   CHECK(!wsi_win32_linear_fits(&a,&image));
   image.base.offsets[0] = 0;
   result = E_FAIL;
   CHECK(wsi_win32_present_by_bridge(&a,&image,bridge) == VK_NOT_READY);
   CHECK(calls == 1 && a.bridge_retry_ms && !b.bridge_retry_ms && address == 0x2000 && !seen_format);
   a.bridge_retry_ms = UINT64_MAX;
   result = S_OK;
   CHECK(wsi_win32_present_by_bridge(&a,&image,bridge) == VK_NOT_READY && calls == 1);
   image.base.blit.memory = VK_NULL_HANDLE;
   CHECK(wsi_win32_present_by_bridge(&b,&image,bridge) == VK_SUCCESS);
   CHECK(calls == 2 && address == 0x1000 && seen_format == 1 && seen_sync == 0);
   a.bridge_retry_ms = 1;
   CHECK(wsi_win32_present_by_bridge(&a,&image,bridge) == VK_SUCCESS && !a.bridge_retry_ms && calls == 3);
   image.base.memory = VK_NULL_HANDLE;
   CHECK(wsi_win32_present_by_bridge(&a,&image,bridge) == VK_NOT_READY && calls == 3);
   image.base.memory = (VkDeviceMemory)(uintptr_t)0x1000;
   ULONG completion = 99;
   result = DXGI_STATUS_OCCLUDED;
   CHECK(wsi_win32_present_by_bridge(&a,&image,bridge,&completion) == VK_SUCCESS && completion == 0);
   result = S_OK;
   CHECK(wsi_win32_present_by_bridge(&a,&image,bridge,&completion) == VK_SUCCESS && completion == PS4_FC_VK);
   const long lost[] = {DXGI_ERROR_DEVICE_HUNG, DXGI_ERROR_DEVICE_REMOVED, DXGI_ERROR_DEVICE_RESET};
   for (auto hr : lost) {
      result = hr;
      CHECK(wsi_win32_present_by_bridge(&a,&image,bridge,&completion) == VK_ERROR_DEVICE_LOST && completion == 0);
   }
   CHECK(mtx_init(&a.acquire_mutex, mtx_plain) == thrd_success);
   CHECK(u_cnd_monotonic_init(&a.acquire_cond) == thrd_success);
   image.state = WSI_IMAGE_DRAWING;
   CHECK(wsi_win32_complete_present(&a,1,VK_ERROR_DEVICE_LOST,&image) == VK_ERROR_DEVICE_LOST);
   CHECK(wsi_win32_complete_present(&a,2,VK_SUCCESS,&image) == VK_ERROR_DEVICE_LOST);
   CHECK(!a.completed_present_id && image.state != WSI_IMAGE_IDLE);
   u_cnd_monotonic_destroy(&a.acquire_cond);
   mtx_destroy(&a.acquire_mutex);
   CHECK(!maps && !image.base.cpu_map);
   b.bridge_only = true;
   CHECK(wsi_win32_map_fallback(&b,&image) == VK_ERROR_SURFACE_LOST_KHR && !maps);
   b.bridge_only = false;
   CHECK(wsi_win32_map_fallback(&b,&image) == VK_ERROR_MEMORY_MAP_FAILED && maps == 1 && !image.base.cpu_map);
   image.base.blit.buffer = (VkBuffer)(uintptr_t)1;
   image.base.blit.memory = (VkDeviceMemory)(uintptr_t)0x2000;
   CHECK(wsi_win32_map_fallback(&b,&image) == VK_SUCCESS && maps == 2 && image.base.cpu_map == mapped);
   CHECK(wsi_win32_map_fallback(&b,&image) == VK_SUCCESS && maps == 2);
   puts("PASS 30,000 acquisitions, atomic release, device loss, FIFO/Immediate, lazy mapping and strict GPU transport");
   CHECK(!image.sw.bmp && wsi_win32_ensure_dib(&a,&image) == VK_SUCCESS);
   HBITMAP bitmap = image.sw.bmp;
   CHECK(bitmap && wsi_win32_ensure_dib(&a,&image) == VK_SUCCESS && bitmap == image.sw.bmp);
   CHECK(image.sw.bmp_row_pitch == 8);
   uint8_t pixels[] = {1,2,3,4,5,6,7,8,0,0,0,0,9,10,11,12,13,14,15,16,0,0,0,0};
   const uint8_t swapped[] = {3,2,1,4,7,6,5,8,11,10,9,12,15,14,13,16};
   image.base.cpu_map = pixels;
   wsi_win32_copy_to_dib(&b,&image);
   CHECK(memcmp(image.sw.ppvBits,swapped,sizeof(swapped)) == 0);
   wsi_win32_copy_to_dib(&a,&image);
   CHECK(memcmp(image.sw.ppvBits,pixels,8) == 0 && memcmp((uint8_t *)image.sw.ppvBits+8,pixels+12,8) == 0);
   image.base.row_pitches[0] = 8;
   wsi_win32_copy_to_dib(&a,&image);
   CHECK(memcmp(image.sw.ppvBits,pixels,16) == 0);
   CHECK(DeleteObject(bitmap));
   puts("PASS Win32 WSI bridge isolation, backoff, VA selection, DIB reuse, pitch and channel order");
   return 0;
}
