// SPDX-License-Identifier: MIT
// This runs only in a disposable test process. No static Vulkan imports or shader compiler.
#pragma once
#include "PatternSpirv.h"

#define VK_WINDOW_PROCS(X) \
    X(vkCreateWin32SurfaceKHR) X(vkDestroySurfaceKHR) X(vkGetPhysicalDeviceSurfaceSupportKHR) \
    X(vkGetPhysicalDeviceSurfaceCapabilitiesKHR) X(vkGetPhysicalDeviceSurfaceFormatsKHR)
#define VK_DRAW_PROCS(X) \
    X(vkCreateSwapchainKHR) X(vkDestroySwapchainKHR) X(vkGetSwapchainImagesKHR) \
    X(vkAcquireNextImageKHR) X(vkQueuePresentKHR) X(vkCreateRenderPass) X(vkDestroyRenderPass) \
    X(vkCreateImageView) X(vkDestroyImageView) X(vkCreateFramebuffer) X(vkDestroyFramebuffer) \
    X(vkCreateShaderModule) X(vkDestroyShaderModule) X(vkCreatePipelineLayout) X(vkDestroyPipelineLayout) \
    X(vkCreateGraphicsPipelines) X(vkDestroyPipeline) X(vkCreateSemaphore) X(vkDestroySemaphore) \
    X(vkCreateFence) X(vkDestroyFence) X(vkWaitForFences) X(vkResetFences) \
    X(vkCmdBeginRenderPass) X(vkCmdEndRenderPass) X(vkCmdBindPipeline) X(vkCmdPushConstants) \
    X(vkCmdDraw) X(vkCmdCopyImageToBuffer) X(vkDeviceWaitIdle)

struct VulkanDraw {
    static constexpr uint32_t width=320, height=180, frames=4, maxImages=16;
    static constexpr uint32_t bytes=width*height*4;
    static constexpr uint64_t timeout=3000000000ull;
    VkInstance instance;
    VkDevice device;
    wchar_t* msg;
    HWND window{};
    VkSurfaceKHR surface{};
    VkSwapchainKHR chain{};
    VkImage images[maxImages]{};
    VkImageView views[maxImages]{};
    VkFramebuffer targets[maxImages]{};
    VkSemaphore ready[maxImages]{};
    VkSemaphore acquired{};
    VkFence done{};
    VkShaderModule shaders[2]{};
    VkPipelineLayout layout{};
    VkPipeline pipeline{};
    VkRenderPass pass{};
    VkFormat format{};
    VkExtent2D size{width,height};
    uint32_t count=maxImages;
    bool submitted=false;
#define VK_DECLARE(name) PFN_##name name{};
    VK_WINDOW_PROCS(VK_DECLARE)
    VK_DRAW_PROCS(VK_DECLARE)
#undef VK_DECLARE
    VulkanDraw(VkInstance i,VkDevice d,wchar_t* m):instance(i),device(d),msg(m){}
    ~VulkanDraw(){
        // May have queued presentation even after a failed readback. The parent
        // process applies its own deadline if the ICD blocks during teardown.
        if(submitted)vkDeviceWaitIdle(device);
        if(done)vkDestroyFence(device,done,nullptr);
        if(acquired)vkDestroySemaphore(device,acquired,nullptr);
        for(uint32_t i=0;i<maxImages;i++){
            if(ready[i])vkDestroySemaphore(device,ready[i],nullptr);
            if(targets[i])vkDestroyFramebuffer(device,targets[i],nullptr);
            if(views[i])vkDestroyImageView(device,views[i],nullptr);
        }
        if(pipeline)vkDestroyPipeline(device,pipeline,nullptr);
        if(layout)vkDestroyPipelineLayout(device,layout,nullptr);
        for(auto shader:shaders)if(shader)vkDestroyShaderModule(device,shader,nullptr);
        if(pass)vkDestroyRenderPass(device,pass,nullptr);
        if(chain)vkDestroySwapchainKHR(device,chain,nullptr);
        if(surface)vkDestroySurfaceKHR(instance,surface,nullptr);
        if(window)DestroyWindow(window);
    }
    bool fail(const wchar_t* reason){swprintf_s(msg,512,L"Vulkan draw test: %ls.",reason);return false;}
    bool load(HMODULE module){
        auto get=reinterpret_cast<PFN_vkGetInstanceProcAddr>(reinterpret_cast<void*>(GetProcAddress(module,"vkGetInstanceProcAddr")));
        if(!get)return fail(L"missing vkGetInstanceProcAddr");
        auto getDevice=reinterpret_cast<PFN_vkGetDeviceProcAddr>(reinterpret_cast<void*>(get(instance,"vkGetDeviceProcAddr")));
        if(!getDevice)return fail(L"missing vkGetDeviceProcAddr");
#define VK_ENTRY(name,func,obj) name=reinterpret_cast<PFN_##name>(reinterpret_cast<void*>(func(obj,#name))); if(!name)return fail(L"missing " L## #name);
#define VK_INST(name) VK_ENTRY(name,get,instance)
#define VK_DEV(name) VK_ENTRY(name,getDevice,device)
        VK_WINDOW_PROCS(VK_INST)
        VK_DRAW_PROCS(VK_DEV)
#undef VK_INST
#undef VK_DEV
#undef VK_ENTRY
#undef VK_WINDOW_PROCS
#undef VK_DRAW_PROCS
        return true;
    }
    bool result(VkResult r,const char* operation){
        if(r==VK_SUCCESS)return true;
        swprintf_s(msg,512,L"Vulkan %hs failed (VkResult %d).%ls",operation,int(r),r==VK_TIMEOUT?L" Fence or acquisition timed out.":L"");
        return false;
    }
#define DRAW(call) do{if(!result((call),#call))return false;}while(0)
    bool makeSurface(VkPhysicalDevice gpu,uint32_t family){
        HINSTANCE app=GetModuleHandleW(nullptr);
        window=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW,L"STATIC",L"Liverpool Vulkan",WS_POPUP,
            16,16,width,height,nullptr,nullptr,app,nullptr);
        if(!window)return fail(L"could not open Win32 surface window");
        ShowWindow(window,SW_SHOWNOACTIVATE);
        VkWin32SurfaceCreateInfoKHR wi{VK_STRUCTURE_TYPE_WIN32_SURFACE_CREATE_INFO_KHR};
        wi.hwnd=window;wi.hinstance=app;
        DRAW(vkCreateWin32SurfaceKHR(instance,&wi,nullptr,&surface));
        VkBool32 supports=VK_FALSE;
        DRAW(vkGetPhysicalDeviceSurfaceSupportKHR(gpu,family,surface,&supports));
        if(!supports)return fail(L"graphics queue cannot present to this window");
        VkSurfaceCapabilitiesKHR caps{};
        DRAW(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(gpu,surface,&caps));
        constexpr VkImageUsageFlags use=VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT|VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
        if((caps.supportedUsageFlags&use)!=use || !(caps.supportedCompositeAlpha&VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR))
            return fail(L"surface lacks color output, transfer readback or opaque composition");
        if((caps.currentExtent.width!=UINT32_MAX && (caps.currentExtent.width!=width || caps.currentExtent.height!=height)) ||
           caps.minImageExtent.width>width || caps.minImageExtent.height>height || caps.maxImageExtent.width<width || caps.maxImageExtent.height<height)
            return fail(L"surface rejected 320 x 180; check display scaling");
        VkSurfaceFormatKHR options[128]{};
        uint32_t n=static_cast<uint32_t>(std::size(options));
        DRAW(vkGetPhysicalDeviceSurfaceFormatsKHR(gpu,surface,&n,options));
        for(uint32_t i=0;i<n;i++){
            if(options[i].colorSpace!=VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)continue;
            const VkFormat f=options[i].format;
            if(f==VK_FORMAT_UNDEFINED || f==VK_FORMAT_B8G8R8A8_UNORM){format=VK_FORMAT_B8G8R8A8_UNORM;break;}
            if(f==VK_FORMAT_R8G8B8A8_UNORM)format=f;
        }
        if(!format)return fail(L"no 8-bit RGBA or BGRA UNORM swap chain format");
        VkSwapchainCreateInfoKHR sc{VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR};
        sc.surface=surface;sc.minImageCount=caps.minImageCount<2?2:caps.minImageCount;
        if(caps.maxImageCount && sc.minImageCount>caps.maxImageCount)sc.minImageCount=caps.maxImageCount;
        if(!sc.minImageCount || sc.minImageCount>maxImages)return fail(L"unsupported swap chain image count");
        sc.imageFormat=format;sc.imageColorSpace=VK_COLOR_SPACE_SRGB_NONLINEAR_KHR;
        sc.imageExtent=size;sc.imageArrayLayers=1;sc.imageUsage=use;
        sc.imageSharingMode=VK_SHARING_MODE_EXCLUSIVE;sc.preTransform=caps.currentTransform;
        sc.compositeAlpha=VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR;sc.presentMode=VK_PRESENT_MODE_FIFO_KHR;
        // Read every pixel even if the test window happens to be obscured.
        sc.clipped=VK_FALSE;
        DRAW(vkCreateSwapchainKHR(device,&sc,nullptr,&chain));
        DRAW(vkGetSwapchainImagesKHR(device,chain,&count,images));
        return (count && count<=maxImages) || fail(L"invalid swap chain image count");
    }
    bool makeTargets(){
        VkAttachmentDescription color{};
        color.format=format;color.samples=VK_SAMPLE_COUNT_1_BIT;color.loadOp=VK_ATTACHMENT_LOAD_OP_DONT_CARE;
        color.storeOp=VK_ATTACHMENT_STORE_OP_STORE;color.stencilLoadOp=VK_ATTACHMENT_LOAD_OP_DONT_CARE;
        color.stencilStoreOp=VK_ATTACHMENT_STORE_OP_DONT_CARE;color.initialLayout=VK_IMAGE_LAYOUT_UNDEFINED;
        color.finalLayout=VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
        VkAttachmentReference ref{0,VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL};
        VkSubpassDescription sub{};
        sub.pipelineBindPoint=VK_PIPELINE_BIND_POINT_GRAPHICS;sub.colorAttachmentCount=1;sub.pColorAttachments=&ref;
        VkSubpassDependency deps[2]{};
        deps[0].srcSubpass=VK_SUBPASS_EXTERNAL;deps[0].dstSubpass=0;
        deps[0].srcStageMask=deps[0].dstStageMask=VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
        deps[0].dstAccessMask=VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;
        deps[1].srcSubpass=0;deps[1].dstSubpass=VK_SUBPASS_EXTERNAL;
        deps[1].srcStageMask=VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;deps[1].dstStageMask=VK_PIPELINE_STAGE_TRANSFER_BIT;
        deps[1].srcAccessMask=VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;deps[1].dstAccessMask=VK_ACCESS_TRANSFER_READ_BIT;
        VkRenderPassCreateInfo rp{VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO};
        rp.attachmentCount=1;rp.pAttachments=&color;rp.subpassCount=1;rp.pSubpasses=&sub;rp.dependencyCount=2;rp.pDependencies=deps;
        DRAW(vkCreateRenderPass(device,&rp,nullptr,&pass));
        VkSemaphoreCreateInfo sem{VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
        DRAW(vkCreateSemaphore(device,&sem,nullptr,&acquired));
        VkFenceCreateInfo fence{VK_STRUCTURE_TYPE_FENCE_CREATE_INFO};
        DRAW(vkCreateFence(device,&fence,nullptr,&done));
        for(uint32_t i=0;i<count;i++){
            VkImageViewCreateInfo vi{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
            vi.image=images[i];vi.viewType=VK_IMAGE_VIEW_TYPE_2D;vi.format=format;
            vi.subresourceRange={VK_IMAGE_ASPECT_COLOR_BIT,0,1,0,1};
            DRAW(vkCreateImageView(device,&vi,nullptr,&views[i]));
            VkFramebufferCreateInfo fb{VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO};
            fb.renderPass=pass;fb.attachmentCount=1;fb.pAttachments=&views[i];fb.width=width;fb.height=height;fb.layers=1;
            DRAW(vkCreateFramebuffer(device,&fb,nullptr,&targets[i]));
            // Queue submission completion alone does not retire presentation waits.
            // Only reuse a present semaphore after its image is reacquired.
            DRAW(vkCreateSemaphore(device,&sem,nullptr,&ready[i]));
        }
        return true;
    }
    bool makePipeline(){
        VkPipelineShaderStageCreateInfo stages[2]{};
        for(unsigned i=0;i<2;i++){
            VkShaderModuleCreateInfo sm{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO};
            sm.codeSize=i?sizeof(spirv_frag):sizeof(spirv_vert);sm.pCode=i?spirv_frag:spirv_vert;
            DRAW(vkCreateShaderModule(device,&sm,nullptr,&shaders[i]));
            stages[i].sType=VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO;
            stages[i].stage=i?VK_SHADER_STAGE_FRAGMENT_BIT:VK_SHADER_STAGE_VERTEX_BIT;
            stages[i].module=shaders[i];stages[i].pName="main";
        }
        VkPushConstantRange param{VK_SHADER_STAGE_FRAGMENT_BIT,0,sizeof(uint32_t)};
        VkPipelineLayoutCreateInfo li{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO};
        li.pushConstantRangeCount=1;li.pPushConstantRanges=&param;
        DRAW(vkCreatePipelineLayout(device,&li,nullptr,&layout));
        VkPipelineVertexInputStateCreateInfo vi{VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO};
        VkPipelineInputAssemblyStateCreateInfo ia{VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO};
        ia.topology=VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST;
        VkViewport viewport{0,0,float(width),float(height),0,1};
        VkRect2D rect{{0,0},size};
        VkPipelineViewportStateCreateInfo vp{VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO};
        vp.viewportCount=1;vp.pViewports=&viewport;vp.scissorCount=1;vp.pScissors=&rect;
        VkPipelineRasterizationStateCreateInfo rs{VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO};
        rs.polygonMode=VK_POLYGON_MODE_FILL;rs.cullMode=VK_CULL_MODE_NONE;rs.lineWidth=1;
        VkPipelineMultisampleStateCreateInfo ms{VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO};
        ms.rasterizationSamples=VK_SAMPLE_COUNT_1_BIT;
        VkPipelineColorBlendAttachmentState out{};
        out.colorWriteMask=VK_COLOR_COMPONENT_R_BIT|VK_COLOR_COMPONENT_G_BIT|VK_COLOR_COMPONENT_B_BIT|VK_COLOR_COMPONENT_A_BIT;
        VkPipelineColorBlendStateCreateInfo blend{VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO};
        blend.attachmentCount=1;blend.pAttachments=&out;
        VkGraphicsPipelineCreateInfo ci{VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO};
        ci.stageCount=2;ci.pStages=stages;ci.pVertexInputState=&vi;ci.pInputAssemblyState=&ia;
        ci.pViewportState=&vp;ci.pRasterizationState=&rs;ci.pMultisampleState=&ms;ci.pColorBlendState=&blend;
        ci.layout=layout;ci.renderPass=pass;ci.basePipelineIndex=-1;
        DRAW(vkCreateGraphicsPipelines(device,VK_NULL_HANDLE,1,&ci,nullptr,&pipeline));
        return true;
    }
    bool verify(uint32_t frame,uint32_t mask,const void* data){
        const auto* pixels=static_cast<const uint32_t*>(data);
        for(uint32_t y=0;y<height;y++)for(uint32_t x=0;x<width;x++){
            uint32_t red=(x&255)^mask,green=(y&255)^mask,blue=((x>>8)|((y>>8)<<3))^165^mask;
            uint32_t expected=0xff000000|(green<<8)|(format==VK_FORMAT_R8G8B8A8_UNORM?(red|(blue<<16)):(blue|(red<<16)));
            uint32_t actual=pixels[y*width+x];
            if(actual!=expected){
                swprintf_s(msg,512,L"Vulkan frame %u pixel (%u,%u) had %08X, expected %08X.",frame+1,x,y,actual,expected);
                return false;
            }
        }
        return true;
    }
    template<class Api> bool run(Api& api,VkPhysicalDevice gpu,uint32_t family,VkQueue queue,const VkMappedMemoryRange& range){
        if(!load(api.module) || !makeSurface(gpu,family) || !makeTargets() || !makePipeline())return false;
        VkCommandBuffer buffers[frames]{};
        VkCommandBufferAllocateInfo ca{VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO};
        ca.commandPool=api.pool;ca.commandBufferCount=frames;
        DRAW(api.vkAllocateCommandBuffers(device,&ca,buffers));
        for(uint32_t frame=0;frame<frames;frame++){
            uint32_t index=0;
            DRAW(vkAcquireNextImageKHR(device,chain,timeout,acquired,VK_NULL_HANDLE,&index));
            if(index>=count)return fail(L"acquired invalid image");
            auto cmd=buffers[frame];
            VkCommandBufferBeginInfo bi{VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO};
            bi.flags=VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
            DRAW(api.vkBeginCommandBuffer(cmd,&bi));
            VkRenderPassBeginInfo begin{VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO};
            begin.renderPass=pass;begin.framebuffer=targets[index];begin.renderArea={{0,0},size};
            vkCmdBeginRenderPass(cmd,&begin,VK_SUBPASS_CONTENTS_INLINE);
            vkCmdBindPipeline(cmd,VK_PIPELINE_BIND_POINT_GRAPHICS,pipeline);
            // Four distinct outputs catch a stale two- or three-frame buffer too.
            uint32_t mask=frame*85;
            vkCmdPushConstants(cmd,layout,VK_SHADER_STAGE_FRAGMENT_BIT,0,sizeof(mask),&mask);
            vkCmdDraw(cmd,3,1,0,0);
            vkCmdEndRenderPass(cmd);
            VkBufferImageCopy copy{};
            copy.imageSubresource={VK_IMAGE_ASPECT_COLOR_BIT,0,0,1};copy.imageExtent={width,height,1};
            vkCmdCopyImageToBuffer(cmd,images[index],VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,api.buffer,1,&copy);
            VkImageMemoryBarrier present{VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER};
            present.srcAccessMask=VK_ACCESS_TRANSFER_READ_BIT;
            present.oldLayout=VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;present.newLayout=VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
            present.srcQueueFamilyIndex=present.dstQueueFamilyIndex=VK_QUEUE_FAMILY_IGNORED;
            present.image=images[index];present.subresourceRange={VK_IMAGE_ASPECT_COLOR_BIT,0,1,0,1};
            VkMemoryBarrier read{VK_STRUCTURE_TYPE_MEMORY_BARRIER};
            read.srcAccessMask=VK_ACCESS_TRANSFER_WRITE_BIT;read.dstAccessMask=VK_ACCESS_HOST_READ_BIT;
            api.vkCmdPipelineBarrier(cmd,VK_PIPELINE_STAGE_TRANSFER_BIT,VK_PIPELINE_STAGE_HOST_BIT|VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT,
                                     0,1,&read,0,nullptr,1,&present);
            DRAW(api.vkEndCommandBuffer(cmd));
            VkPipelineStageFlags stage=VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
            VkSubmitInfo submit{VK_STRUCTURE_TYPE_SUBMIT_INFO};
            submit.waitSemaphoreCount=1;submit.pWaitSemaphores=&acquired;submit.pWaitDstStageMask=&stage;
            submit.commandBufferCount=1;submit.pCommandBuffers=&cmd;
            submit.signalSemaphoreCount=1;submit.pSignalSemaphores=&ready[index];
            if(frame)DRAW(vkResetFences(device,1,&done));
            DRAW(api.vkQueueSubmit(queue,1,&submit,done));
            submitted=true;
            DRAW(vkWaitForFences(device,1,&done,VK_TRUE,timeout));
            DRAW(api.vkInvalidateMappedMemoryRanges(device,1,&range));
            if(!verify(frame,mask,api.mapping))return false;
            VkPresentInfoKHR info{VK_STRUCTURE_TYPE_PRESENT_INFO_KHR};
            info.waitSemaphoreCount=1;info.pWaitSemaphores=&ready[index];
            info.swapchainCount=1;info.pSwapchains=&chain;info.pImageIndices=&index;
            DRAW(vkQueuePresentKHR(queue,&info));
        }
        DRAW(vkDeviceWaitIdle(device));submitted=false;
        return true;
    }
#undef DRAW
};
