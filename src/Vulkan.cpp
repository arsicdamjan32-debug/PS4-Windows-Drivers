// SPDX-License-Identifier: MIT
// Exercise the standalone Windows Vulkan loader separately from DXVK's hosted RADV.
#include "../native/ps4_model.h"
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <wincrypt.h>
#ifdef _WIN64
#include "../native/loader_hash.h"
#else
#include "../native/loader_hash32.h"
#endif
#define VK_NO_PROTOTYPES
#define VK_USE_PLATFORM_WIN32_KHR
#include <vulkan/vulkan.h>
#include <cwchar>
#include <iterator>
#include <cstring>

namespace {
#include "VulkanDraw.h"
// Keep the loader and its directory open without delete/write sharing while
// verifying and loading it. Never search PATH, the working directory or games.
struct ScopedLoaderFile {
    HANDLE handle;
    ~ScopedLoaderFile() { if (handle!=INVALID_HANDLE_VALUE) CloseHandle(handle); }
    bool regular(bool directory) const {
        BY_HANDLE_FILE_INFORMATION info{};
        return handle!=INVALID_HANDLE_VALUE && GetFileInformationByHandle(handle,&info) &&
               !(info.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT) &&
               !!(info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)==directory;
    }
};

bool matchesLoader(HANDLE file) {
    HCRYPTPROV provider{};
    HCRYPTHASH hash{};
    if (!CryptAcquireContextW(&provider,nullptr,nullptr,PROV_RSA_AES,CRYPT_VERIFYCONTEXT)) return false;
    bool valid=false;
    if (CryptCreateHash(provider,CALG_SHA_256,0,0,&hash)) {
        BYTE block[16384],digest[32];
        static_assert(sizeof(digest)==sizeof(kPanelVulkanSHA256));
        DWORD bytes=0,size=sizeof(digest);
        while (ReadFile(file,block,sizeof(block),&bytes,nullptr)) {
            if (!bytes) {
                valid=CryptGetHashParam(hash,HP_HASHVAL,digest,&size,0) && size==sizeof(digest) &&
                      std::memcmp(digest,kPanelVulkanSHA256,sizeof(digest))==0;
                break;
            }
            if (!CryptHashData(hash,block,bytes,0)) break;
        }
        CryptDestroyHash(hash);
    }
    CryptReleaseContext(provider,0);
    return valid;
}

HMODULE panelLoader(const wchar_t*& reason) {
    HMODULE self{};
    reason=L"Panel loader path unavailable.";
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
                            reinterpret_cast<LPCWSTR>(kPanelVulkanSHA256),&self)) return nullptr;
    wchar_t path[MAX_PATH];
    const DWORD n=GetModuleFileNameW(self,path,MAX_PATH);
    if (!n || n>=MAX_PATH) return nullptr;
    auto slash=wcsrchr(path,L'\\');
    if (!slash || slash-path+std::size(L"\\Vulkan\\vulkan-1.dll")>MAX_PATH) return nullptr;
    *slash=L'\0';
    wcscat_s(path,L"\\Vulkan");
    reason=sizeof(void*)==4?L"Extract Panel\\Win32\\Vulkan from the matching kit.":L"Extract Panel\\Vulkan from the matching kit.";
    ScopedLoaderFile dir{CreateFileW(path,FILE_READ_ATTRIBUTES,FILE_SHARE_READ,nullptr,OPEN_EXISTING,
                                     FILE_FLAG_BACKUP_SEMANTICS|FILE_FLAG_OPEN_REPARSE_POINT,nullptr)};
    if (!dir.regular(true)) return nullptr;
    wcscat_s(path,L"\\vulkan-1.dll");
    ScopedLoaderFile file{CreateFileW(path,GENERIC_READ,FILE_SHARE_READ,nullptr,OPEN_EXISTING,
                                      FILE_FLAG_OPEN_REPARSE_POINT|FILE_FLAG_SEQUENTIAL_SCAN,nullptr)};
    if (!file.regular(false)) return nullptr;
    reason=L"Panel loader verification failed. Re-extract this kit.";
    if (!matchesLoader(file.handle)) return nullptr;
    HMODULE loader=LoadLibraryExW(path,nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!loader) {
        reason=L"Verified panel loader failed to load. Check Windows components including cfgmgr32.dll.";
        return nullptr;
    }
    wchar_t loaded[MAX_PATH];
    const DWORD count=GetModuleFileNameW(loader,loaded,MAX_PATH);
    if (!count || count>=MAX_PATH || _wcsicmp(path,loaded)) {
        FreeLibrary(loader);
        return nullptr;
    }
    return loader;
}

const wchar_t* systemLoaderIssue(DWORD loadError, DWORD attributes, DWORD attrError) {
    if (attributes==INVALID_FILE_ATTRIBUTES && (attrError==ERROR_FILE_NOT_FOUND || attrError==ERROR_PATH_NOT_FOUND))
        return L"is missing";
    if (loadError==ERROR_MOD_NOT_FOUND && attributes!=INVALID_FILE_ATTRIBUTES)
        return L"exists but a dependency may be missing";
    if (loadError==ERROR_BAD_EXE_FORMAT) return L"or a dependency is invalid or the wrong architecture";
    if (loadError==ERROR_ACCESS_DENIED) return L"access was denied";
    return L"failed to load";
}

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
    UINT expectedPci{};
    LUID expectedLuid{};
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

    int run(bool host, wchar_t* msg, const wchar_t* path) {
        module=LoadLibraryExW(path,nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (module) return probe(host,msg);
        const DWORD code=GetLastError();
        const wchar_t* system=sizeof(void*)==4?L"SysWOW64":L"System32";
        const DWORD attributes=GetFileAttributesW(path);
        const wchar_t* issue=systemLoaderIssue(code,attributes,GetLastError());
        const wchar_t* why=nullptr;
        module=panelLoader(why);
        if (!module) {
            swprintf_s(msg,512,L"%ls\\vulkan-1.dll %ls (Windows %lu). Install or repair the matching Vulkan Runtime. %ls",system,issue,code,why);
            return 0;
        }
        wchar_t detail[512]{};
        int passed=probe(host,detail);
        swprintf_s(msg,512,L"Panel-only loader in use. %.285ls Separately, %ls\\vulkan-1.dll %ls (Windows %lu). Install or repair the matching Vulkan Runtime for games.",
                   detail,system,issue,code);
        return passed;
    }

    int probe(bool host, wchar_t* msg) {
#define LOAD_PROC(name) \
        name=reinterpret_cast<PFN_##name>(reinterpret_cast<void*>(GetProcAddress(module,#name))); \
        if (!name) { swprintf_s(msg,512,L"Vulkan loader is missing %hs.",#name); return 0; }
        VK_PROBE_FUNCTIONS(LOAD_PROC)
#undef LOAD_PROC
#undef VK_PROBE_FUNCTIONS
#define CHECK(call) do { \
        const VkResult result=(call); \
        if (result!=VK_SUCCESS) { \
            const wchar_t* hint=result==VK_ERROR_INITIALIZATION_FAILED ? \
                                (host ? L" VK_ERROR_INITIALIZATION_FAILED. Check the matching Vulkan driver (ICD)." : \
                                 L" VK_ERROR_INITIALIZATION_FAILED. Check Startup details for Live WDDM Stage 8 and verify the matching Vulkan driver (ICD).") : \
                                result==VK_ERROR_INCOMPATIBLE_DRIVER ? L" Check the installed matching Vulkan ICD." : \
                                result==VK_ERROR_EXTENSION_NOT_PRESENT ? L" Windows presentation support is missing." : L""; \
            swprintf_s(msg,512,L"%hs returned VkResult %d.%ls",#call,int(result),hint); \
            return 0; \
        } \
    } while(0)
        const char* extensions[]={VK_KHR_SURFACE_EXTENSION_NAME,VK_KHR_WIN32_SURFACE_EXTENSION_NAME};
        // The packaged RADV WDDM winsys exposes the kernel adapter LUID via
        // core Vulkan 1.1. Keep the independent host loader smoke test at 1.0.
        VkApplicationInfo app{VK_STRUCTURE_TYPE_APPLICATION_INFO};
        app.apiVersion=VK_API_VERSION_1_1;
        VkInstanceCreateInfo ci{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};
        if(!host)ci.pApplicationInfo=&app;
        ci.enabledExtensionCount=std::size(extensions);
        ci.ppEnabledExtensionNames=extensions;
        VkInstance newInstance{};
        CHECK(vkCreateInstance(&ci,nullptr,&newInstance));
        instance=newInstance;

        VkPhysicalDevice devices[32]{};
        uint32_t count=std::size(devices);
        CHECK(vkEnumeratePhysicalDevices(instance,&count,devices));
        PFN_vkGetPhysicalDeviceProperties2 properties2{};
        if(!host){
            if(!expectedPci){
                wcscpy_s(msg,512,L"Vulkan loader ran. No live ps4gpu adapter for a hardware test.");return 0;
            }
            auto proc=reinterpret_cast<PFN_vkGetInstanceProcAddr>(reinterpret_cast<void*>(GetProcAddress(module,"vkGetInstanceProcAddr")));
            if(proc)properties2=reinterpret_cast<PFN_vkGetPhysicalDeviceProperties2>(reinterpret_cast<void*>(proc(instance,"vkGetPhysicalDeviceProperties2")));
            if(!properties2){
                wcscpy_s(msg,512,L"Vulkan 1.1 adapter identity queries are unavailable. Check the matching runtime.");return 0;
            }
        }
        bool identityMismatch=false;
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
            if(!host){
                static_assert(sizeof(expectedLuid)==VK_LUID_SIZE);
                VkPhysicalDeviceIDProperties id{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ID_PROPERTIES};
                VkPhysicalDeviceProperties2 identity{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2};
                identity.pNext=&id;
                properties2(devices[i],&identity);
                if(expectedPci!=((props.deviceID<<16)|props.vendorID) || !id.deviceLUIDValid ||
                   std::memcmp(&expectedLuid,id.deviceLUID,sizeof(expectedLuid))!=0){
                    identityMismatch=true;
                    continue;
                }
            }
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
                     identityMismatch ? L"The Vulkan device did not match the live PS4 PCI ID and adapter LUID. Check the installed ICD." :
                     host ? L"No hardware Vulkan GPU found." : L"No PS4 Vulkan GPU found. Check the active matching display driver and Vulkan ICD.");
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
        bc.size=VulkanDraw::bytes;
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
        VulkanDraw draw(instance,device,msg);
        if(!draw.run(*this,gpu,family,queue,range))return 0;
        swprintf_s(msg,512,L"Vulkan %u.%u.%u on %.110hs (%04X:%04X). 4 KiB GPU readback passed. 4 draws and presents / 230400 pixels verified.",
            VK_API_VERSION_MAJOR(props.apiVersion),VK_API_VERSION_MINOR(props.apiVersion),VK_API_VERSION_PATCH(props.apiVersion),
            props.deviceName,props.vendorID,props.deviceID);
        return 1;
    }
};
} // namespace

// Gpu.cpp supplies the live miniport identity. This stays independent of DXGI
// and D3D imports for native/loader_test.py's standalone loader tests.
int probeVulkanAdapter(bool host,UINT pci,LUID luid,wchar_t* msg) {
    if (!msg) return 0;
    wchar_t path[MAX_PATH];
    constexpr wchar_t suffix[]=L"\\vulkan-1.dll";
    UINT length=GetSystemDirectoryW(path,MAX_PATH);
    if (!length || length>MAX_PATH-std::size(suffix)) {
        wcscpy_s(msg,512,L"Cannot locate the Windows system directory.");
        return 0;
    }
    wcscat_s(path,suffix);
    VulkanProbe test{};
    test.expectedPci=pci;test.expectedLuid=luid;
    return test.run(host,msg,path);
}
