// SPDX-License-Identifier: MIT
// Exercise the exact Win32 WSI implementation with a synthetic GPU address and
// a fake bridge. The GDI fallback writes into a real offscreen DIB.
#include "wsi_common_win32.cpp"

#define CHECK(expr) do { if (!(expr)) { fprintf(stderr,"WSI check failed at line %d: %s\n",__LINE__,#expr); return 1; } } while (0)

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
   wsi_device dev{};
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
   const long lost[] = {DXGI_ERROR_DEVICE_HUNG, DXGI_ERROR_DEVICE_REMOVED, DXGI_ERROR_DEVICE_RESET};
   for (auto hr : lost) {
      result = hr;
      CHECK(wsi_win32_present_by_bridge(&a,&image,bridge) == VK_ERROR_DEVICE_LOST);
   }
   CHECK(mtx_init(&a.acquire_mutex, mtx_plain) == thrd_success);
   CHECK(u_cnd_monotonic_init(&a.acquire_cond) == thrd_success);
   image.state = WSI_IMAGE_DRAWING;
   CHECK(wsi_win32_complete_present(&a,1,VK_ERROR_DEVICE_LOST,&image) == VK_ERROR_DEVICE_LOST);
   CHECK(wsi_win32_complete_present(&a,2,VK_SUCCESS,&image) == VK_ERROR_DEVICE_LOST);
   CHECK(!a.completed_present_id && image.state != WSI_IMAGE_IDLE);
   u_cnd_monotonic_destroy(&a.acquire_cond);
   mtx_destroy(&a.acquire_mutex);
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
