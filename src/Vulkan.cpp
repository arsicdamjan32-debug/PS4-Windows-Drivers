// SPDX-License-Identifier: MIT
// Exercise the standalone Windows Vulkan loader separately from DXVK's hosted RADV.
#include "../native/ps4_model.h"
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#define VK_NO_PROTOTYPES
#define VK_USE_PLATFORM_WIN32_KHR
#include <vulkan/vulkan.h>
#include <cwchar>
#include <iterator>

namespace {
// Resolve all dispatch entries before allocating resources. Missing or incomplete
// Vulkan installations must not make LiverpoolGpu.dll fail to load.
#define VK_PROBE_FUNCTIONS(X) \
    X(vkCreateInstance) X(vkDestroyInstance) X(vkEnumeratePhysicalDevices) \
    X(vkGetPhysicalDeviceProperties) X(vkGetPhysicalDeviceQueueFamilyProperties) \
    X(vkGetPhysicalDeviceMemoryProperties) X(vkGetPhysicalDeviceWin32PresentationSupportKHR) \
    X(vkCreateDevice) X(vkDestroyDevice) X(vkGetDeviceQueue) \
    X(vkCreateBuffer) X(vkDestroyBuffer) X(vkGetBufferMemoryRequirements) \
    X(vkAllocateMemory) X(vkFreeMemory) X(vkBindBufferMemory) \
    X(vkCreateCommandPool) X(vkDestroyCommandPool) X(vkAllocateCommandBuffers) \
    X(vkBeginCommandBuffer) X(vkCmdFillBuffer) X(vkCmdPipelineBarrier) X(vkEndCommandBuffer) \
    X(vkQueueSubmit) X(vkQueueWaitIdle) X(vkMapMemory) X(vkInvalidateMappedMemoryRanges) X(vkUnmapMemory)

struct VulkanProbe {
    HMODULE module{};
    VkInstance instance{};
    VkDevice device{};
    VkCommandPool pool{};
    VkBuffer buffer{};
    VkDeviceMemory memory{};
    void* mapping{};
#define DECLARE_PROC(name) PFN_##name name{};
    VK_PROBE_FUNCTIONS(DECLARE_PROC)
#undef DECLARE_PROC

    ~VulkanProbe() {
        if (mapping) vkUnmapMemory(device,memory);
        if (pool) vkDestroyCommandPool(device,pool,nullptr);
        if (buffer) vkDestroyBuffer(device,buffer,nullptr);
        if (memory) vkFreeMemory(device,memory,nullptr);
        if (device) vkDestroyDevice(device,nullptr);
        if (instance) vkDestroyInstance(instance,nullptr);
        if (module) FreeLibrary(module);
    }

    int run(bool host, wchar_t* msg) {
        wchar_t path[MAX_PATH];
        constexpr wchar_t suffix[]=L"\\vulkan-1.dll";
        UINT length=GetSystemDirectoryW(path,MAX_PATH);
        if (!length || length>MAX_PATH-std::size(suffix)) {
            wcscpy_s(msg,512,L"Cannot locate the Windows system directory.");
            return 0;
        }
        wcscat_s(path,suffix);
        module=LoadLibraryExW(path,nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!module) {
            swprintf_s(msg,512,L"Cannot load System32\\vulkan-1.dll (Windows error %lu). Check the x64 Vulkan Runtime.",GetLastError());
            return 0;
        }
#define LOAD_PROC(name) \
        name=reinterpret_cast<PFN_##name>(reinterpret_cast<void*>(GetProcAddress(module,#name))); \
        if (!name) { swprintf_s(msg,512,L"Vulkan loader is missing %hs.",#name); return 0; }
        VK_PROBE_FUNCTIONS(LOAD_PROC)
#undef LOAD_PROC
#undef VK_PROBE_FUNCTIONS
#define CHECK(call) do { \
        const VkResult result=(call); \
        if (result!=VK_SUCCESS) { \
            const wchar_t* hint=result==VK_ERROR_INCOMPATIBLE_DRIVER ? L" Check the installed x64 Vulkan ICD." : \
                                result==VK_ERROR_EXTENSION_NOT_PRESENT ? L" Windows presentation support is missing." : L""; \
            swprintf_s(msg,512,L"%hs returned VkResult %d.%ls",#call,int(result),hint); \
            return 0; \
        } \
    } while(0)
        const char* extensions[]={VK_KHR_SURFACE_EXTENSION_NAME,VK_KHR_WIN32_SURFACE_EXTENSION_NAME};
        VkInstanceCreateInfo ci{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};
        ci.enabledExtensionCount=std::size(extensions);
        ci.ppEnabledExtensionNames=extensions;
        VkInstance newInstance{};
        CHECK(vkCreateInstance(&ci,nullptr,&newInstance));
        instance=newInstance;

        VkPhysicalDevice devices[32]{};
        uint32_t count=std::size(devices);
        CHECK(vkEnumeratePhysicalDevices(instance,&count,devices));
        VkPhysicalDevice gpu{};
        VkPhysicalDeviceProperties props{};
        uint32_t family=0;
        bool matched=false;
        for (uint32_t i=0;i<count && !gpu;++i) {
            vkGetPhysicalDeviceProperties(devices[i],&props);
            if (props.deviceType!=VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU &&
                props.deviceType!=VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU) continue;
            if (!host && (props.vendorID!=0x1002 || props.deviceID>0xffff ||
                (props.deviceID!=0x9924 && !Ps4Liverpool((props.deviceID<<16)|props.vendorID)))) continue;
            matched=true;
            VkQueueFamilyProperties queues[32]{};
            uint32_t n=std::size(queues);
            vkGetPhysicalDeviceQueueFamilyProperties(devices[i],&n,queues);
            for (family=0;family<n;++family) {
                if (queues[family].queueCount && (queues[family].queueFlags&VK_QUEUE_GRAPHICS_BIT) &&
                    vkGetPhysicalDeviceWin32PresentationSupportKHR(devices[i],family)) {
                    gpu=devices[i];
                    break;
                }
            }
        }
        if (!gpu) {
            wcscpy_s(msg,512,matched ? L"No Vulkan graphics queue supports Win32 presentation." :
                     host ? L"No hardware Vulkan GPU found." : L"No PS4 Vulkan GPU found. Check the active x64 display driver and Vulkan ICD.");
            return 0;
        }
        const float priority=1.f;
        VkDeviceQueueCreateInfo queueInfo{VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO};
        queueInfo.queueFamilyIndex=family;
        queueInfo.queueCount=1;
        queueInfo.pQueuePriorities=&priority;
        const char* swapchain=VK_KHR_SWAPCHAIN_EXTENSION_NAME;
        VkDeviceCreateInfo dc{VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO};
        dc.queueCreateInfoCount=1;
        dc.pQueueCreateInfos=&queueInfo;
        dc.enabledExtensionCount=1;
        dc.ppEnabledExtensionNames=&swapchain;
        VkDevice newDevice{};
        CHECK(vkCreateDevice(gpu,&dc,nullptr,&newDevice));
        device=newDevice;
        VkQueue queue{};
        vkGetDeviceQueue(device,family,0,&queue);

        // A graphics queue also accepts transfer commands. Write a pattern on the
        // GPU and validate every word on the CPU, including non-coherent heaps.
        constexpr uint32_t bytes=4096, pattern=0x9a37de15;
        VkBufferCreateInfo bc{VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO};
        bc.size=bytes;
        bc.usage=VK_BUFFER_USAGE_TRANSFER_DST_BIT;
        VkBuffer newBuffer{};
        CHECK(vkCreateBuffer(device,&bc,nullptr,&newBuffer));
        buffer=newBuffer;
        VkMemoryRequirements req{};
        vkGetBufferMemoryRequirements(device,buffer,&req);
        VkPhysicalDeviceMemoryProperties heaps{};
        vkGetPhysicalDeviceMemoryProperties(gpu,&heaps);
        VkMemoryAllocateInfo alloc{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO};
        alloc.allocationSize=req.size;
        for (;alloc.memoryTypeIndex<heaps.memoryTypeCount;++alloc.memoryTypeIndex) {
            if ((req.memoryTypeBits&(1u<<alloc.memoryTypeIndex)) &&
                (heaps.memoryTypes[alloc.memoryTypeIndex].propertyFlags&VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT)) break;
        }
        if (alloc.memoryTypeIndex==heaps.memoryTypeCount) {
            wcscpy_s(msg,512,L"Vulkan transfer buffer has no CPU-readable memory type.");
            return 0;
        }
        VkDeviceMemory newMemory{};
        CHECK(vkAllocateMemory(device,&alloc,nullptr,&newMemory));
        memory=newMemory;
        CHECK(vkBindBufferMemory(device,buffer,memory,0));
        VkCommandPoolCreateInfo pc{VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO};
        pc.queueFamilyIndex=family;
        VkCommandPool newPool{};
        CHECK(vkCreateCommandPool(device,&pc,nullptr,&newPool));
        pool=newPool;
        VkCommandBufferAllocateInfo ca{VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO};
        ca.commandPool=pool;
        ca.commandBufferCount=1;
        VkCommandBuffer cmd{};
        CHECK(vkAllocateCommandBuffers(device,&ca,&cmd));
        VkCommandBufferBeginInfo begin{VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO};
        begin.flags=VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
        CHECK(vkBeginCommandBuffer(cmd,&begin));
        vkCmdFillBuffer(cmd,buffer,0,bytes,pattern);
        VkMemoryBarrier barrier{VK_STRUCTURE_TYPE_MEMORY_BARRIER};
        barrier.srcAccessMask=VK_ACCESS_TRANSFER_WRITE_BIT;
        barrier.dstAccessMask=VK_ACCESS_HOST_READ_BIT;
        vkCmdPipelineBarrier(cmd,VK_PIPELINE_STAGE_TRANSFER_BIT,VK_PIPELINE_STAGE_HOST_BIT,0,1,&barrier,0,nullptr,0,nullptr);
        CHECK(vkEndCommandBuffer(cmd));
        VkSubmitInfo submit{VK_STRUCTURE_TYPE_SUBMIT_INFO};
        submit.commandBufferCount=1;
        submit.pCommandBuffers=&cmd;
        CHECK(vkQueueSubmit(queue,1,&submit,VK_NULL_HANDLE));
        CHECK(vkQueueWaitIdle(queue));
        void* newMapping{};
        CHECK(vkMapMemory(device,memory,0,VK_WHOLE_SIZE,0,&newMapping));
        mapping=newMapping;
        VkMappedMemoryRange range{VK_STRUCTURE_TYPE_MAPPED_MEMORY_RANGE};
        range.memory=memory;
        range.size=VK_WHOLE_SIZE;
        CHECK(vkInvalidateMappedMemoryRanges(device,1,&range));
#undef CHECK
        auto words=static_cast<const uint32_t*>(mapping);
        for (uint32_t i=0;i<bytes/sizeof(*words);++i) {
            if (words[i]!=pattern) {
                swprintf_s(msg,512,L"Vulkan GPU readback mismatch at word %u (0x%08X).",i,words[i]);
                return 0;
            }
        }
        swprintf_s(msg,512,L"Vulkan %u.%u.%u on %hs (%04X:%04X). Win32 support and 4 KiB GPU readback passed.",
            VK_API_VERSION_MAJOR(props.apiVersion),VK_API_VERSION_MINOR(props.apiVersion),VK_API_VERSION_PATCH(props.apiVersion),
            props.deviceName,props.vendorID,props.deviceID);
        return 1;
    }
};
} // namespace

extern "C" __declspec(dllexport) int VulkanTest(int host,wchar_t* msg) {
    if (!msg) return 0;
    return VulkanProbe{}.run(host!=0,msg);
}
