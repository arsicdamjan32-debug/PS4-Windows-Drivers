// SPDX-License-Identifier: MIT
// Native process for exercising either bitness of the packaged UMDs without
// registering them, opening a PS4 adapter, or installing anything on the host.
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <cwchar>
#include <initializer_list>
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan_core.h>

#define CHECK(x) do { if (!(x)) { \
    std::fprintf(stderr,"UMD check failed at %d: %s (win32 %lu)\n",__LINE__,#x,GetLastError()); \
    return 1; } } while (false)

static HMODULE module(const wchar_t *name) {
    wchar_t path[32768];
    DWORD n=GetFullPathNameW(name,ARRAYSIZE(path),path,nullptr);
    if (!n || n>=ARRAYSIZE(path)) return nullptr;
    HMODULE m=LoadLibraryExW(path,nullptr,LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!m) std::fwprintf(stderr,L"Cannot load %s (%lu)\n",path,GetLastError());
    return m;
}

template<class Fn> static Fn entry(HMODULE m,const char *name) {
    FARPROC p=GetProcAddress(m,name);
    Fn f=nullptr;
    static_assert(sizeof(f)==sizeof(p),"ABI");
    std::memcpy(&f,&p,sizeof(f));
    return f;
}

struct Contract { uint32_t data[17]; };
static int vulkan(const wchar_t *name,Contract &contract) {
    HMODULE icd=module(name);
    CHECK(icd);
    auto get=entry<PFN_vkGetInstanceProcAddr>(icd,"vk_icdGetInstanceProcAddr");
    auto negotiate=entry<VkResult (VKAPI_PTR *)(uint32_t*)>(icd,"vk_icdNegotiateLoaderICDInterfaceVersion");
    uint32_t version=7;
    CHECK(get && negotiate && negotiate(&version)==VK_SUCCESS && version==7);
    using Host=VkResult(VKAPI_PTR *)(uint32_t,Contract*);
    auto query=reinterpret_cast<Host>(get(nullptr,"bc250GetHostContract"));
    CHECK(query && query(sizeof(contract),nullptr)==VK_ERROR_INITIALIZATION_FAILED);
    CHECK(query(sizeof(contract)-1,&contract)==VK_ERROR_INITIALIZATION_FAILED);
    CHECK(query(sizeof(contract),&contract)==VK_SUCCESS && contract.data[2]==sizeof(void*));
    auto create=reinterpret_cast<PFN_vkCreateInstance>(get(nullptr,"vkCreateInstance"));
    const char *extensions[]={"VK_KHR_surface","VK_KHR_win32_surface"};
    VkInstanceCreateInfo info={};
    info.sType=VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO;
    info.enabledExtensionCount=ARRAYSIZE(extensions);
    info.ppEnabledExtensionNames=extensions;
    VkInstance instance=VK_NULL_HANDLE;
    CHECK(create && create(&info,nullptr,&instance)==VK_SUCCESS && instance);
    CHECK(get(instance,"vk_icdEnumerateAdapterPhysicalDevices") && get(instance,"vkCreateWin32SurfaceKHR") &&
          get(instance,"vkGetPhysicalDeviceWin32PresentationSupportKHR") && get(instance,"vkCreateDevice") &&
          get(instance,"vkGetDeviceProcAddr"));
    auto destroy=reinterpret_cast<PFN_vkDestroyInstance>(get(instance,"vkDestroyInstance"));
    CHECK(destroy);
    destroy(instance,nullptr);
    CHECK(FreeLibrary(icd));
    return 0;
}

static int gl(const wchar_t *driver,const wchar_t *bridge) {
    // The real ICD must expose pixel formats on a development PC through its
    // explicitly requested test path. This makes no claim of GPU acceleration.
    CHECK(SetEnvironmentVariableW(L"LIBGL_ALWAYS_SOFTWARE",L"1"));
    CHECK(SetEnvironmentVariableW(L"GALLIUM_DRIVER",L"radeonsi"));
    HMODULE umd=module(bridge);
    CHECK(umd);
    using Present=HRESULT(__cdecl *)(void*,uint64_t,unsigned,unsigned,unsigned,unsigned,unsigned);
    auto present=entry<Present>(umd,"WindowBridgePresentLinear");
    CHECK(present && GetProcAddress(umd,"OpenAdapter10"));
    void *w=reinterpret_cast<void*>(static_cast<uintptr_t>(1));
    CHECK(present(nullptr,4096,2,1,8,0,0)==E_INVALIDARG);
    CHECK(present(w,1,2,1,8,0,0)==E_INVALIDARG);
    CHECK(present(w,4096,2,1,4,0,0)==E_INVALIDARG);
    CHECK(present(w,4096,0x40000001,1,4,0,0)==E_INVALIDARG);
    CHECK(present(w,UINT64_MAX-4095,2,1024,8,0,0)==E_INVALIDARG);
    CHECK(present(w,4096,2,1,8,2,0)==E_INVALIDARG);
    HMODULE icd=module(driver);
    CHECK(icd);
    auto count=entry<unsigned(__cdecl *)(unsigned)>(icd,"PS4WglPresentCount");
    CHECK(count && count(0)==0x50534701u && count(7)==~0u && count(~0u)==~0u);
    for(unsigned i=1;i<=6;i++)CHECK(count(i)==0);
    using Formats=int(WINAPI *)(HDC,int,UINT,PIXELFORMATDESCRIPTOR*);
    auto formats=entry<Formats>(icd,"DrvDescribePixelFormat");
    CHECK(formats && GetProcAddress(icd,"DrvSwapBuffers") && GetProcAddress(icd,"DrvSetPixelFormat") &&
          GetProcAddress(icd,"DrvCreateContext") && GetProcAddress(icd,"DrvValidateVersion"));
    HDC dc=GetDC(nullptr);
    CHECK(dc && formats(dc,1,0,nullptr)>0);
    CHECK(ReleaseDC(nullptr,dc));
    return 0;
}

static int dxvk(const wchar_t *driver) {
    // Pinned bc250_dxvk_engine.h ABI 1.5, with a 1.4 prefix test.
    struct Functions { uint32_t size,version; FARPROC fn[5]; };
    HMODULE dll=module(driver);
    CHECK(dll);
    auto get=entry<HRESULT (WINAPI *)(uint32_t,Functions*)>(dll,"Bc250DxvkEngineGetFuncs");
    Functions t={};
    CHECK(get && get(0x10005,nullptr)==E_INVALIDARG && get(0x10005,&t)==E_INVALIDARG);
    t.size=sizeof(t)-sizeof(t.fn[0]);
    CHECK(get(0x20000,&t)==E_NOINTERFACE && get(0x10004,&t)==S_OK && !t.fn[4]);
    t.size=sizeof(t);
    CHECK(get(0x10005,&t)==S_OK && t.version==0x10005);
    for (const auto p:t.fn) CHECK(p);
    return 0;
}

static int vkd3d(const wchar_t *engine,const wchar_t *shell) {
    // bc250_vkd3d_engine.h 1.11. Require both the shell's entry point and
    // the engine ABI, including the 1.0 and 1.10 prefix behavior.
    struct Functions { uint32_t size,version; FARPROC fn[15]; };
    HMODULE lib=module(engine),umd=module(shell);
    CHECK(lib && umd && GetProcAddress(umd,"OpenAdapter12"));
    auto get=entry<HRESULT (WINAPI *)(uint32_t,Functions*)>(lib,"Bc250Vkd3dEngineGetFuncs");
    Functions f={};
    CHECK(get && get(0x1000b,nullptr)==E_INVALIDARG && get(0x1000b,&f)==E_INVALIDARG);
    f.size=sizeof(f);
    CHECK(get(0x20000,&f)==E_NOINTERFACE);
    for (unsigned minor : {11u,10u,0u}) {
        CHECK(get(0x10000+minor,&f)==S_OK && f.size==sizeof(f) && f.version==0x1000b);
        const unsigned n=minor==11 ? 15 : minor==10 ? 13 : 1;
        for (unsigned i=0;i<15;i++) CHECK((f.fn[i]!=nullptr)==(i<n));
    }
    return 0;
}

int wmain(int argc,wchar_t **argv) {
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX);
    CHECK(argc>=3);
    if (!wcscmp(argv[1],L"vulkan")) {
        Contract first={};
        CHECK(!vulkan(argv[2],first));
        for (int i=3;i<argc;++i) {
            Contract next={};
            CHECK(!vulkan(argv[i],next));
            CHECK(!std::memcmp(&first,&next,sizeof(first)));
        }
    } else if (!wcscmp(argv[1],L"gl")) {
        CHECK(argc==4 && !gl(argv[2],argv[3]));
    } else if (!wcscmp(argv[1],L"dxvk")) {
        CHECK(argc==3 && !dxvk(argv[2]));
    } else if (!wcscmp(argv[1],L"vkd3d")) {
        CHECK(argc==4 && !vkd3d(argv[2],argv[3]));
    } else return 2;
    std::printf("PASS %zu-bit native loader and %ls contract\n",sizeof(void*)*8,argv[1]);
    return 0;
}
