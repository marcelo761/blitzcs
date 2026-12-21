// Blitz3DCS Vulkan renderer. SDL provides the window, input and the Vulkan loader; rendering talks to
// Vulkan 1.3 directly. Textures live in one bindless table, each draw's constants go into a per-frame
// storage buffer selected by a push constant, and meshes are suballocated from shared buffers, so a draw
// records only the state that changed, a push constant and the draw itself.
// A Blitz display is single-threaded. Passes stay open across consecutive draws.
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>
#include "shaders.h"
#include <SDL3/SDL.h>
#include <SDL3/SDL_vulkan.h>
#include <algorithm>
#include <atomic>
#include <cstdio>
#include <cstring>
#include <stdexcept>
#include <string>
#include <utility>
#include <vector>
#ifdef _WIN32
#define NOMINMAX
#include <dxgi.h>
#include <dwmapi.h>
#include <wrl/client.h>
#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "user32.lib")
#endif

namespace {
using U = Uint32;
using Size = VkDeviceSize;
// The texture table sizes; IMAGES and CUBES in the fragment shaders must match.
constexpr U maxImages = 16384, maxCubes = 1024;
// Submissions the CPU may record ahead of the GPU. Windowed presentation can hold the queue until the
// compositor takes a frame, so unsynced flips need room to keep rendering meanwhile.
constexpr int frameCount = 8;
constexpr VkFormat rgba = VK_FORMAT_R8G8B8A8_UNORM, depthFormat = VK_FORMAT_D32_SFLOAT;
constexpr U vertexSize = 56, sceneSize = 53 * 16, materialSize = 26 * 16;
constexpr Size stagingChunk = 4u << 20, flushBytes = 64u << 20;

#define VK_GLOBAL(X) X(vkCreateInstance) X(vkEnumerateInstanceLayerProperties) X(vkEnumerateInstanceExtensionProperties)
#define VK_INSTANCE(X)                                                                                     \
    X(vkDestroyInstance) X(vkEnumeratePhysicalDevices) X(vkGetPhysicalDeviceProperties)                    \
    X(vkGetPhysicalDeviceProperties2) X(vkGetPhysicalDeviceFeatures2)                                      \
    X(vkGetPhysicalDeviceQueueFamilyProperties) X(vkGetPhysicalDeviceMemoryProperties)                     \
    X(vkGetPhysicalDeviceMemoryProperties2)                                                                \
    X(vkGetPhysicalDeviceFormatProperties) X(vkEnumerateDeviceExtensionProperties)                         \
    X(vkGetPhysicalDeviceSurfaceSupportKHR) X(vkGetPhysicalDeviceSurfaceCapabilitiesKHR)                   \
    X(vkGetPhysicalDeviceSurfaceFormatsKHR) X(vkGetPhysicalDeviceSurfacePresentModesKHR)                   \
    X(vkCreateDevice) X(vkGetDeviceProcAddr) X(vkCreateDebugUtilsMessengerEXT)                             \
    X(vkDestroyDebugUtilsMessengerEXT)
#define VK_DEVICE(X)                                                                                       \
    X(vkDestroyDevice) X(vkGetDeviceQueue) X(vkDeviceWaitIdle) X(vkCreateSwapchainKHR)                     \
    X(vkDestroySwapchainKHR) X(vkGetSwapchainImagesKHR) X(vkAcquireNextImageKHR) X(vkQueuePresentKHR)      \
    X(vkQueueSubmit2) X(vkCreateCommandPool) X(vkDestroyCommandPool) X(vkResetCommandPool)                 \
    X(vkAllocateCommandBuffers) X(vkBeginCommandBuffer) X(vkEndCommandBuffer) X(vkCreateFence)             \
    X(vkDestroyFence) X(vkWaitForFences) X(vkResetFences) X(vkGetFenceStatus) X(vkCreateSemaphore)         \
    X(vkDestroySemaphore) X(vkAllocateMemory) X(vkFreeMemory) X(vkMapMemory) X(vkCreateBuffer)             \
    X(vkDestroyBuffer) X(vkGetBufferMemoryRequirements) X(vkBindBufferMemory) X(vkCreateImage)             \
    X(vkDestroyImage) X(vkGetImageMemoryRequirements) X(vkBindImageMemory) X(vkCreateImageView)            \
    X(vkDestroyImageView) X(vkCreateSampler) X(vkDestroySampler) X(vkCreateShaderModule)                   \
    X(vkDestroyShaderModule) X(vkCreateDescriptorSetLayout) X(vkDestroyDescriptorSetLayout)                \
    X(vkCreatePipelineLayout) X(vkDestroyPipelineLayout) X(vkCreateDescriptorPool)                         \
    X(vkDestroyDescriptorPool) X(vkAllocateDescriptorSets) X(vkFreeDescriptorSets)                         \
    X(vkUpdateDescriptorSets) X(vkCreateGraphicsPipelines) X(vkDestroyPipeline) X(vkCreatePipelineCache)   \
    X(vkDestroyPipelineCache) X(vkCmdBeginRendering) X(vkCmdEndRendering) X(vkCmdPipelineBarrier2)         \
    X(vkCmdBindPipeline) X(vkCmdBindDescriptorSets) X(vkCmdBindVertexBuffers) X(vkCmdBindIndexBuffer)      \
    X(vkCmdPushConstants) X(vkCmdDraw) X(vkCmdDrawIndexed) X(vkCmdSetViewport) X(vkCmdSetScissor)          \
    X(vkCmdCopyBuffer) X(vkCmdCopyBufferToImage) X(vkCmdCopyImageToBuffer) X(vkCmdCopyImage)               \
    X(vkCmdBlitImage)
#define DECLARE(name) PFN_##name name;
VK_GLOBAL(DECLARE) VK_INSTANCE(DECLARE) VK_DEVICE(DECLARE)
#undef DECLARE

bool deviceLostState = false;
std::atomic<int> valErrors{0}, valWarnings{0};

void vkCheck(VkResult r, const char *call) {
    if (r == VK_ERROR_DEVICE_LOST)
        deviceLostState = true;
    if (r < 0)
        throw std::runtime_error(std::string(call) + " failed with VkResult " + std::to_string(int(r)));
}
#define VK(call) vkCheck(call, #call)
#define FAIL(ret)                                                                                          \
    catch (const std::exception &ex) {                                                                     \
        SDL_SetError("%s", ex.what());                                                                     \
        return ret;                                                                                        \
    }

// Device memory is suballocated from large blocks; Vulkan caps the number of allocations.
struct Block {
    VkDeviceMemory memory;
    Size size;
    U type;
    bool image, dedicated;
    char *mapped;
    std::vector<std::pair<Size, Size>> free; // offset and length, sorted by offset
};
struct Alloc {
    Block *block{};
    Size offset{}, size{};
    char *data() const { return block->mapped + offset; }
};
struct Buffer {
    VkBuffer buffer{};
    Alloc memory;
    Size size{};
    char *data() const { return memory.data(); }
};
enum Kind { Color, Depth, Multisample, Cube };
struct Tex {
    VkImage image{};
    VkImageView view{}, target{}; // sampled view and the level 0 attachment view
    Alloc memory;
    U w{}, h{}, levels{1};
    Kind kind{Color};
    VkImageLayout layout{VK_IMAGE_LAYOUT_UNDEFINED};
    int slot{-1}; // index in the image or cube table
    bool dirty{}, changed{true};
    Tex *depth{};
    // A cube map samples six ordinary face textures; faces copy into it when they changed since the last draw.
    Tex *faces[6]{};
    bool cube() const { return kind == Cube; }
};
// Meshes share large vertex and index buffers, so consecutive draws rarely rebind them.
struct Span {
    U chunk, offset, length; // in elements of the pool
};
struct Pool {
    VkBufferUsageFlags usage;
    U stride, chunkElements;
    struct Chunk {
        Buffer buffer;
        std::vector<std::pair<U, U>> free;
    };
    std::vector<Chunk> chunks;
};
struct Mesh {
    U vertices, indices;
    Span v{}, i{};
    // A mesh rewritten on several nearby frames is streamed instead: its data stays in memory here and is
    // written into the frame's staging memory when drawn, which the draw reads directly.
    bool streaming{};
    std::vector<unsigned char> shadow;
    U usedVertices{}, usedIndices{};
    VkBuffer streamBuffer{};
    Size streamOffset{};
    Uint64 streamSerial{};
    Uint64 lastUpdate{};
    int streak{};
    VkDevice dev{};
};
struct Garbage {
    VkImage image{};
    VkImageView views[2]{};
    VkBuffer buffer{};
    Alloc memory;
    int imageSlot{-1}, cubeSlot{-1};
    VkDescriptorSet set{};
};
struct Frame {
    VkCommandPool pool{};
    VkCommandBuffer cmd{};
    VkFence fence{};
    VkSemaphore acquired{};
    bool pending{};
    Uint64 serial{};
    std::vector<Buffer> staging;
    size_t stagingIndex{};
    Size stagingUsed{}, stagedBytes{};
    Buffer scenes, materials; // per-draw records
    U capacity{}, draws{};
    VkDescriptorSet set{};
    std::vector<Garbage> garbage;
};
struct MeshPushConstants {
    U record{}, samplers{}, stageCount{}, vertexFlags{}, textures[8]{};
};
struct MeshBatch {
    MeshPushConstants constants;
    U indexCount{}, instanceCount{}, firstIndex{};
    int vertexOffset{};
};
struct Context {
    VkInstance instance{};
    VkDebugUtilsMessengerEXT messenger{};
    VkSurfaceKHR surface{};
    VkPhysicalDevice gpu{};
    VkDevice dev{};
    VkQueue queue{};
    U family{};
    VkPhysicalDeviceMemoryProperties memory{};
    VkPhysicalDeviceLimits limits{};
    bool fillModeNonSolid{};
    bool bresenhamLines{};
    bool memoryBudget{};
    bool minimized{};
    int drawableWidth{}, drawableHeight{};
    int validationMode{}; // 0=off, 1=validation, 2=validation+sync
    SDL_Window *win{};
    bool loaded{};
    std::vector<Block *> blocks;
    VkSampler samplers[4]{};
    VkDescriptorSetLayout recordLayout{}, textureLayout{};
    VkPipelineLayout layout{};
    VkDescriptorPool recordPool{}, texturePool{};
    VkDescriptorSet textures{};
    VkShaderModule shaders[4]{};
    VkPipelineCache cache{};
    VkPipeline pipes[4096]{};
    std::vector<int> freeImages, freeCubes;
    int nextImage{}, nextCube{};
    Frame frames[frameCount];
    int frame{};
    bool recording{};
    Uint64 serial{};
    Tex back, white, whiteCube, ms, z;
    Tex *target{}, *sceneTarget{};
    MeshBatch batch;
    bool inPass{}, scene{}, passDepth{}, msNeedsRestore{}, vsync = true;
    // Pooled mesh copies are separated from the draws that read the shared buffers.
    bool buffersRead{}, buffersWritten{};
    VkSampleCountFlagBits samples{VK_SAMPLE_COUNT_1_BIT};
    float view[4]{};
    VkSwapchainKHR swapchain{};
    VkFormat swapFormat{};
    VkExtent2D extent{};
    VkPresentModeKHR presentMode{};
    std::vector<VkImage> swapImages;
    std::vector<VkSemaphore> rendered;
    bool swapDirty = true;
    // An unsynced flip acquires with this fence and holds the image until the presentation engine releases it.
    VkFence acquireFence{};
    bool held{};
    U heldIndex{};
    Uint64 presents{};
    Pool vertices{VK_BUFFER_USAGE_VERTEX_BUFFER_BIT, vertexSize, 1u << 19};
    Pool indices{VK_BUFFER_USAGE_INDEX_BUFFER_BIT, 4, 1u << 21};
    struct {
        VkPipeline pipe;
        VkBuffer v, i;
        Size vOffset, iOffset;
    } bound{};
} c;
// BLITZCS_VK_TRACE=1 prints per-frame averages to stderr every 300 presents.
struct Trace {
    bool on = SDL_getenv("BLITZCS_VK_TRACE") != nullptr;
    Uint64 frames{}, passes{}, uploads{}, draws{}, meshCommands{}, instancedMeshes{}, mips{}, restores{}, shown{}, barriers{}, acquireTicks{},
        frameTicks{}, fenceTicks{}, drawTicks{}, last{};
    void report() {
        if (!on || ++frames % 300)
            return;
        double ms = 1000.0 / double(SDL_GetPerformanceFrequency()), n = 300;
        fprintf(stderr,
                "Blitz3DCS vk: frame=%.2fms acquire=%.2fms fence=%.2fms vkdraw=%.2fms passes=%.1f barriers=%.1f "
                "uploads=%.1f draws=%.1f meshCommands=%.1f instancedMeshes=%.1f "
                "mipgen=%.1f msRestore=%.1f shown=%.2f vsync=%d\n",
                frameTicks * ms / n, acquireTicks * ms / n, fenceTicks * ms / n, drawTicks * ms / n, passes / n,
                barriers / n, uploads / n, draws / n, meshCommands / n, instancedMeshes / n, mips / n,
                restores / n, shown / n, int(c.vsync));
        passes = uploads = draws = meshCommands = instancedMeshes = mips = restores = shown = barriers =
            acquireTicks = frameTicks = fenceTicks = drawTicks = 0;
    }
} trace;
Uint64 now() { return SDL_GetPerformanceCounter(); }

U memoryType(U bits, VkMemoryPropertyFlags need, VkMemoryPropertyFlags want) {
    for (int pass = 0; pass < 2; pass++)
        for (U i = 0; i < c.memory.memoryTypeCount; i++) {
            auto required = pass ? need : need | want;
            if ((bits & (1u << i)) && (c.memory.memoryTypes[i].propertyFlags & required) == required)
                return i;
        }
    throw std::runtime_error("no suitable Vulkan memory type");
}
Alloc allocate(const VkMemoryRequirements &r, VkMemoryPropertyFlags need, VkMemoryPropertyFlags want,
               bool image) {
    U type = memoryType(r.memoryTypeBits, need, want);
    bool host = c.memory.memoryTypes[type].propertyFlags & VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT;
    Size blockSize = host ? 16u << 20 : 64u << 20;
    bool dedicated = r.size > blockSize / 2;
    if (!dedicated)
        for (auto b : c.blocks) {
            if (b->dedicated || b->type != type || b->image != image)
                continue;
            auto &free = b->free;
            for (size_t k = 0; k < free.size(); k++) {
                Size off = free[k].first, end = off + free[k].second;
                Size start = (off + r.alignment - 1) / r.alignment * r.alignment;
                if (start + r.size > end)
                    continue;
                Size tail = end - start - r.size;
                if (start > off) {
                    free[k].second = start - off;
                    if (tail)
                        free.insert(free.begin() + k + 1, {start + r.size, tail});
                } else if (tail)
                    free[k] = {start + r.size, tail};
                else
                    free.erase(free.begin() + k);
                return {b, start, r.size};
            }
        }
    Size size = dedicated ? r.size : blockSize;
    VkMemoryAllocateInfo ai{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO};
    ai.allocationSize = size;
    ai.memoryTypeIndex = type;
    VkDeviceMemory memory;
    VK(vkAllocateMemory(c.dev, &ai, nullptr, &memory));
    auto b = new Block{memory, size, type, image, dedicated, nullptr, {}};
    if (host) {
        void *mapped;
        if (vkMapMemory(c.dev, memory, 0, VK_WHOLE_SIZE, 0, &mapped) < 0) {
            vkFreeMemory(c.dev, memory, nullptr);
            delete b;
            throw std::runtime_error("vkMapMemory failed");
        }
        b->mapped = static_cast<char *>(mapped);
    }
    if (!dedicated)
        b->free.push_back({r.size, size - r.size});
    c.blocks.push_back(b);
    return {b, 0, r.size};
}
void release(Alloc a) {
    auto b = a.block;
    if (!b)
        return;
    if (b->dedicated) {
        vkFreeMemory(c.dev, b->memory, nullptr);
        c.blocks.erase(std::find(c.blocks.begin(), c.blocks.end(), b));
        delete b;
        return;
    }
    auto &free = b->free;
    auto it = free.insert(std::lower_bound(free.begin(), free.end(), std::make_pair(a.offset, Size(0))),
                          {a.offset, a.size});
    if (it + 1 != free.end() && it->first + it->second == (it + 1)->first) {
        it->second += (it + 1)->second;
        free.erase(it + 1);
    }
    if (it != free.begin() && (it - 1)->first + (it - 1)->second == it->first) {
        (it - 1)->second += it->second;
        free.erase(it);
    }
}
Buffer makeBuffer(Size size, VkBufferUsageFlags usage, VkMemoryPropertyFlags need,
                  VkMemoryPropertyFlags want = 0) {
    Buffer b;
    b.size = size;
    VkBufferCreateInfo bi{VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO};
    bi.size = size;
    bi.usage = usage;
    VK(vkCreateBuffer(c.dev, &bi, nullptr, &b.buffer));
    VkMemoryRequirements r;
    vkGetBufferMemoryRequirements(c.dev, b.buffer, &r);
    try {
        b.memory = allocate(r, need, want, false);
        VK(vkBindBufferMemory(c.dev, b.buffer, b.memory.block->memory, b.memory.offset));
    } catch (...) {
        vkDestroyBuffer(c.dev, b.buffer, nullptr);
        release(b.memory);
        throw;
    }
    return b;
}
void destroyNow(Buffer &b) {
    if (b.buffer)
        vkDestroyBuffer(c.dev, b.buffer, nullptr);
    release(b.memory);
    b = {};
}
void destroyNow(Tex &t) {
    if (t.depth) {
        destroyNow(*t.depth);
        delete t.depth;
    }
    if (t.view)
        vkDestroyImageView(c.dev, t.view, nullptr);
    if (t.target)
        vkDestroyImageView(c.dev, t.target, nullptr);
    if (t.image)
        vkDestroyImage(c.dev, t.image, nullptr);
    release(t.memory);
    if (t.slot >= 0)
        (t.cube() ? c.freeCubes : c.freeImages).push_back(t.slot);
    t = {};
}
void collect(Frame &f) {
    for (auto &g : f.garbage) {
        for (auto v : g.views)
            if (v)
                vkDestroyImageView(c.dev, v, nullptr);
        if (g.image)
            vkDestroyImage(c.dev, g.image, nullptr);
        if (g.buffer)
            vkDestroyBuffer(c.dev, g.buffer, nullptr);
        release(g.memory);
        if (g.imageSlot >= 0)
            c.freeImages.push_back(g.imageSlot);
        if (g.cubeSlot >= 0)
            c.freeCubes.push_back(g.cubeSlot);
        if (g.set)
            vkFreeDescriptorSets(c.dev, c.recordPool, 1, &g.set);
    }
    f.garbage.clear();
}

// Frames. Everything recorded between two submissions belongs to one frame slot; its resources are
// reused or released once the slot's fence shows the GPU finished with it.
void bindRecords(Frame &f) {
    VkDescriptorSet sets[] = {f.set, c.textures};
    vkCmdBindDescriptorSets(f.cmd, VK_PIPELINE_BIND_POINT_GRAPHICS, c.layout, 0, 2, sets, 0, nullptr);
}
void growRecords(Frame &f) {
    U capacity = f.capacity ? f.capacity * 2 : 2048;
    auto scenes = makeBuffer(Size(capacity) * sceneSize, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT,
                             VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
                             VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
    Buffer materials;
    VkDescriptorSet set{};
    try {
        materials = makeBuffer(Size(capacity) * materialSize, VK_BUFFER_USAGE_STORAGE_BUFFER_BIT,
                               VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
                               VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
        VkDescriptorSetAllocateInfo ai{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO};
        ai.descriptorPool = c.recordPool;
        ai.descriptorSetCount = 1;
        ai.pSetLayouts = &c.recordLayout;
        VK(vkAllocateDescriptorSets(c.dev, &ai, &set));
    } catch (...) {
        destroyNow(scenes);
        destroyNow(materials);
        throw;
    }
    VkDescriptorBufferInfo info[] = {{scenes.buffer, 0, VK_WHOLE_SIZE}, {materials.buffer, 0, VK_WHOLE_SIZE}};
    VkWriteDescriptorSet w[2]{};
    for (U i = 0; i < 2; i++) {
        w[i].sType = VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET;
        w[i].dstSet = set;
        w[i].dstBinding = i;
        w[i].descriptorCount = 1;
        w[i].descriptorType = VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;
        w[i].pBufferInfo = &info[i];
    }
    vkUpdateDescriptorSets(c.dev, 2, w, 0, nullptr);
    if (f.set) {
        // The records already written stay valid for the draws that use them until the slot is reused.
        Garbage g;
        g.buffer = f.scenes.buffer;
        g.memory = f.scenes.memory;
        g.set = f.set;
        f.garbage.push_back(g);
        Garbage m;
        m.buffer = f.materials.buffer;
        m.memory = f.materials.memory;
        f.garbage.push_back(m);
    }
    f.scenes = scenes;
    f.materials = materials;
    f.set = set;
    f.capacity = capacity;
    f.draws = 0;
}
void startFrame() {
    auto &f = c.frames[c.frame];
    if (f.pending) {
        Uint64 t0 = now();
        VK(vkWaitForFences(c.dev, 1, &f.fence, VK_TRUE, UINT64_MAX));
        trace.fenceTicks += now() - t0;
        f.pending = false;
    }
    VK(vkResetFences(c.dev, 1, &f.fence));
    collect(f);
    for (size_t k = f.staging.size(); k-- > 0;)
        if (f.staging[k].size > stagingChunk) {
            destroyNow(f.staging[k]);
            f.staging.erase(f.staging.begin() + k);
        }
    f.stagingIndex = 0;
    f.stagingUsed = f.stagedBytes = 0;
    f.draws = 0;
    VK(vkResetCommandPool(c.dev, f.pool, 0));
    VkCommandBufferBeginInfo bi{VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO};
    bi.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
    VK(vkBeginCommandBuffer(f.cmd, &bi));
    f.serial = ++c.serial;
    c.recording = true;
    c.bound = {};
    c.buffersRead = true; // earlier submissions may still read the shared mesh buffers
    c.buffersWritten = false;
    if (!f.set)
        growRecords(f);
    bindRecords(f);
}
Frame &cur() {
    if (!c.recording)
        startFrame();
    return c.frames[c.frame];
}
VkCommandBuffer cmd() { return cur().cmd; }
void flushMeshBatch() {
    auto &b = c.batch;
    if (!b.instanceCount)
        return;
    auto cb = c.frames[c.frame].cmd;
    vkCmdPushConstants(cb, c.layout, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0,
                       sizeof b.constants, &b.constants);
    vkCmdDrawIndexed(cb, b.indexCount, b.instanceCount, b.firstIndex, b.vertexOffset, 0);
    if (trace.on) {
        trace.meshCommands++;
        if (b.instanceCount > 1)
            trace.instancedMeshes += b.instanceCount;
    }
    b.instanceCount = 0;
}
void endPass() {
    if (c.inPass) {
        flushMeshBatch();
        vkCmdEndRendering(c.frames[c.frame].cmd);
        c.inPass = false;
    }
}
void endFrame(VkSemaphore wait, VkSemaphore signal) {
    auto &f = c.frames[c.frame];
    endPass();
    VK(vkEndCommandBuffer(f.cmd));
    VkCommandBufferSubmitInfo cb{VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO};
    cb.commandBuffer = f.cmd;
    // Only the final blit into the swapchain image waits for it.
    VkSemaphoreSubmitInfo w{VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO}, s{VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO};
    w.semaphore = wait;
    w.stageMask = VK_PIPELINE_STAGE_2_BLIT_BIT;
    s.semaphore = signal;
    s.stageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
    VkSubmitInfo2 si{VK_STRUCTURE_TYPE_SUBMIT_INFO_2};
    si.waitSemaphoreInfoCount = wait ? 1 : 0;
    si.pWaitSemaphoreInfos = &w;
    si.commandBufferInfoCount = 1;
    si.pCommandBufferInfos = &cb;
    si.signalSemaphoreInfoCount = signal ? 1 : 0;
    si.pSignalSemaphoreInfos = &s;
    c.recording = false;
    VK(vkQueueSubmit2(c.queue, 1, &si, f.fence));
    f.pending = true;
    c.frame = (c.frame + 1) % frameCount;
}
void flush() {
    if (c.recording)
        endFrame(VK_NULL_HANDLE, VK_NULL_HANDLE);
}
// Host-visible memory of the current frame, for uploads and streamed meshes.
struct Staged {
    VkBuffer buffer;
    Size offset;
    char *data;
};
Staged stage(Size size, Size align = 16) {
    auto &f = cur();
    for (;;) {
        if (f.stagingIndex < f.staging.size()) {
            auto &b = f.staging[f.stagingIndex];
            Size off = (f.stagingUsed + align - 1) / align * align;
            if (off + size <= b.size) {
                f.stagingUsed = off + size;
                return {b.buffer, off, b.data() + off};
            }
            f.stagingIndex++;
            f.stagingUsed = 0;
            continue;
        }
        f.staging.push_back(makeBuffer(std::max(size, stagingChunk),
                                       VK_BUFFER_USAGE_TRANSFER_SRC_BIT | VK_BUFFER_USAGE_VERTEX_BUFFER_BIT |
                                           VK_BUFFER_USAGE_INDEX_BUFFER_BIT,
                                       VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT));
    }
}
// Bounds the staging memory of a long run of uploads without a present.
void uploaded(Size bytes) {
    trace.uploads++;
    if ((c.frames[c.frame].stagedBytes += bytes) > flushBytes)
        flush();
}

// Barriers. Every transition is a full dependency; they only happen when a resource changes role.
VkImageAspectFlags aspect(const Tex &t) {
    return t.kind == Depth ? VK_IMAGE_ASPECT_DEPTH_BIT : VK_IMAGE_ASPECT_COLOR_BIT;
}
struct Barriers {
    VkImageMemoryBarrier2 list[6]{};
    U count{};
    void add(Tex &t, VkImageLayout layout, bool force = false) {
        if (t.layout == layout && !force)
            return;
        auto &b = list[count++];
        b.sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2;
        b.srcStageMask = b.dstStageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
        b.srcAccessMask = VK_ACCESS_2_MEMORY_WRITE_BIT;
        b.dstAccessMask = VK_ACCESS_2_MEMORY_READ_BIT | VK_ACCESS_2_MEMORY_WRITE_BIT;
        b.oldLayout = t.layout;
        b.newLayout = layout;
        b.srcQueueFamilyIndex = b.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
        b.image = t.image;
        b.subresourceRange = {aspect(t), 0, VK_REMAINING_MIP_LEVELS, 0, VK_REMAINING_ARRAY_LAYERS};
        t.layout = layout;
    }
    void flush() {
        if (!count)
            return;
        VkDependencyInfo d{VK_STRUCTURE_TYPE_DEPENDENCY_INFO};
        d.imageMemoryBarrierCount = count;
        d.pImageMemoryBarriers = list;
        vkCmdPipelineBarrier2(c.frames[c.frame].cmd, &d);
        trace.barriers++;
        count = 0;
    }
};
void transition(Tex &t, VkImageLayout layout, bool force = false) {
    Barriers b;
    b.add(t, layout, force);
    if (b.count) {
        cur();
        endPass();
        b.flush();
    }
}
void memoryBarrier() {
    VkMemoryBarrier2 m{VK_STRUCTURE_TYPE_MEMORY_BARRIER_2};
    m.srcStageMask = m.dstStageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
    m.srcAccessMask = VK_ACCESS_2_MEMORY_WRITE_BIT;
    m.dstAccessMask = VK_ACCESS_2_MEMORY_READ_BIT | VK_ACCESS_2_MEMORY_WRITE_BIT;
    VkDependencyInfo d{VK_STRUCTURE_TYPE_DEPENDENCY_INFO};
    d.memoryBarrierCount = 1;
    d.pMemoryBarriers = &m;
    vkCmdPipelineBarrier2(cmd(), &d);
    trace.barriers++;
}
void levelBarrier(Tex &t, U level, U count, VkImageLayout from, VkImageLayout to) {
    VkImageMemoryBarrier2 b{VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2};
    b.srcStageMask = b.dstStageMask = VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT;
    b.srcAccessMask = VK_ACCESS_2_MEMORY_WRITE_BIT;
    b.dstAccessMask = VK_ACCESS_2_MEMORY_READ_BIT | VK_ACCESS_2_MEMORY_WRITE_BIT;
    b.oldLayout = from;
    b.newLayout = to;
    b.srcQueueFamilyIndex = b.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
    b.image = t.image;
    b.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, level, count, 0, 1};
    VkDependencyInfo d{VK_STRUCTURE_TYPE_DEPENDENCY_INFO};
    d.imageMemoryBarrierCount = 1;
    d.pImageMemoryBarriers = &b;
    vkCmdPipelineBarrier2(c.frames[c.frame].cmd, &d);
    trace.barriers++;
}

// Textures.
int takeSlot(bool cube) {
    auto &free = cube ? c.freeCubes : c.freeImages;
    if (!free.empty()) {
        int s = free.back();
        free.pop_back();
        return s;
    }
    int &next = cube ? c.nextCube : c.nextImage;
    if (next >= int(cube ? maxCubes : maxImages))
        throw std::runtime_error("too many textures for the Vulkan texture table");
    return next++;
}
void publish(const Tex &t) {
    VkDescriptorImageInfo info{VK_NULL_HANDLE, t.view, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL};
    VkWriteDescriptorSet w{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET};
    w.dstSet = c.textures;
    w.dstBinding = t.cube() ? 1 : 0;
    w.dstArrayElement = U(t.slot);
    w.descriptorCount = 1;
    w.descriptorType = VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE;
    w.pImageInfo = &info;
    vkUpdateDescriptorSets(c.dev, 1, &w, 0, nullptr);
}
VkImageView makeView(const Tex &t, VkImageViewType type, U levels, U layers) {
    VkImageViewCreateInfo vi{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
    vi.image = t.image;
    vi.viewType = type;
    vi.format = t.kind == Depth ? depthFormat : rgba;
    vi.subresourceRange = {aspect(t), 0, levels, 0, layers};
    VkImageView view;
    VK(vkCreateImageView(c.dev, &vi, nullptr, &view));
    return view;
}
Tex makeTexture(U w, U h, U levels, Kind kind, VkSampleCountFlagBits samples = VK_SAMPLE_COUNT_1_BIT) {
    Tex t;
    t.w = w;
    t.h = h;
    t.levels = levels;
    t.kind = kind;
    VkImageCreateInfo ii{VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO};
    ii.flags = kind == Cube ? VK_IMAGE_CREATE_CUBE_COMPATIBLE_BIT : 0;
    ii.imageType = VK_IMAGE_TYPE_2D;
    ii.format = kind == Depth ? depthFormat : rgba;
    ii.extent = {w, h, 1};
    ii.mipLevels = levels;
    ii.arrayLayers = kind == Cube ? 6 : 1;
    ii.samples = samples;
    ii.tiling = VK_IMAGE_TILING_OPTIMAL;
    ii.usage = kind == Depth         ? VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT
               : kind == Multisample ? VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT
               : kind == Cube        ? VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT
                                     : VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT |
                                    VK_IMAGE_USAGE_TRANSFER_SRC_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT;
    ii.initialLayout = VK_IMAGE_LAYOUT_UNDEFINED;
    VK(vkCreateImage(c.dev, &ii, nullptr, &t.image));
    try {
        VkMemoryRequirements r;
        vkGetImageMemoryRequirements(c.dev, t.image, &r);
        t.memory = allocate(r, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, 0, true);
        VK(vkBindImageMemory(c.dev, t.image, t.memory.block->memory, t.memory.offset));
        if (kind == Color || kind == Cube) {
            t.view = makeView(t, kind == Cube ? VK_IMAGE_VIEW_TYPE_CUBE : VK_IMAGE_VIEW_TYPE_2D, levels,
                              kind == Cube ? 6 : 1);
            t.slot = takeSlot(kind == Cube);
            publish(t);
        }
        if (kind != Cube)
            t.target = makeView(t, VK_IMAGE_VIEW_TYPE_2D, 1, 1);
    } catch (...) {
        destroyNow(t);
        throw;
    }
    return t;
}
// Destroys the texture once the GPU no longer uses it.
void discard(Tex &t) {
    if (!t.image)
        return;
    auto &f = cur();
    if (t.depth) {
        discard(*t.depth);
        delete t.depth;
    }
    Garbage g;
    g.image = t.image;
    g.views[0] = t.view;
    g.views[1] = t.target;
    g.memory = t.memory;
    (t.cube() ? g.cubeSlot : g.imageSlot) = t.slot;
    f.garbage.push_back(g);
    t = {};
}
void discard(Buffer &b) {
    if (!b.buffer)
        return;
    Garbage g;
    g.buffer = b.buffer;
    g.memory = b.memory;
    cur().garbage.push_back(g);
    b = {};
}

// Pipelines.
VkPipeline pipeline(bool mesh, int blend, bool multisampled, int depthMode = 2, bool twoSided = true,
                    bool wire = false, bool hasDepth = true, bool viewportClear = false, bool writeColor = true,
                    bool flipped = false) {
    int key = blend | (depthMode << 2) | (mesh << 4) | (twoSided << 5) | (wire << 6) | (multisampled << 7) |
              (!hasDepth << 8) | (viewportClear << 9) | (!writeColor << 10) | (flipped << 11);
    if (c.pipes[key])
        return c.pipes[key];
    VkPipelineShaderStageCreateInfo stages[2]{};
    for (int i = 0; i < 2; i++) {
        stages[i].sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO;
        stages[i].stage = i ? VK_SHADER_STAGE_FRAGMENT_BIT : VK_SHADER_STAGE_VERTEX_BIT;
        stages[i].module = c.shaders[(mesh ? 0 : 2) + i];
        stages[i].pName = "main";
    }
    VkVertexInputBindingDescription binding{0, vertexSize, VK_VERTEX_INPUT_RATE_VERTEX};
    VkVertexInputAttributeDescription attributes[] = {{0, 0, VK_FORMAT_R32G32B32_SFLOAT, 0},
                                                      {1, 0, VK_FORMAT_R32G32B32A32_SFLOAT, 12},
                                                      {2, 0, VK_FORMAT_R32G32B32_SFLOAT, 28},
                                                      {3, 0, VK_FORMAT_R32G32_SFLOAT, 40},
                                                      {4, 0, VK_FORMAT_R32G32_SFLOAT, 48}};
    VkPipelineVertexInputStateCreateInfo vertex{VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO};
    if (mesh) {
        vertex.vertexBindingDescriptionCount = 1;
        vertex.pVertexBindingDescriptions = &binding;
        vertex.vertexAttributeDescriptionCount = 5;
        vertex.pVertexAttributeDescriptions = attributes;
    }
    VkPipelineInputAssemblyStateCreateInfo assembly{VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO};
    assembly.topology = mesh ? VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST : VK_PRIMITIVE_TOPOLOGY_TRIANGLE_STRIP;
    VkPipelineViewportStateCreateInfo viewport{VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO};
    viewport.viewportCount = viewport.scissorCount = 1;
    VkPipelineRasterizationStateCreateInfo raster{VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO};
    raster.polygonMode = wire && c.fillModeNonSolid ? VK_POLYGON_MODE_LINE : VK_POLYGON_MODE_FILL;
    raster.cullMode = mesh && !twoSided ? VK_CULL_MODE_BACK_BIT : VK_CULL_MODE_NONE;
    // Viewports are flipped to keep Direct3D's orientation. Mirror passes reflect the view, which reverses the
    // winding of every triangle.
    raster.frontFace = mesh && !flipped ? VK_FRONT_FACE_CLOCKWISE : VK_FRONT_FACE_COUNTER_CLOCKWISE;
    raster.lineWidth = 1;
    VkPipelineMultisampleStateCreateInfo multisample{VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO};
    multisample.rasterizationSamples = multisampled ? c.samples : VK_SAMPLE_COUNT_1_BIT;
    VkPipelineDepthStencilStateCreateInfo depth{VK_STRUCTURE_TYPE_PIPELINE_DEPTH_STENCIL_STATE_CREATE_INFO};
    bool withDepth = (mesh || viewportClear) && hasDepth;
    if (withDepth) {
        depth.depthTestEnable = depthMode != 2;
        depth.depthWriteEnable = depthMode == 0;
        depth.depthCompareOp = viewportClear ? VK_COMPARE_OP_ALWAYS : VK_COMPARE_OP_LESS_OR_EQUAL;
    }
    VkPipelineColorBlendAttachmentState color{};
    color.blendEnable = blend != 0;
    color.srcColorBlendFactor = blend == 2 ? VK_BLEND_FACTOR_DST_COLOR : VK_BLEND_FACTOR_SRC_ALPHA;
    color.dstColorBlendFactor = blend == 2   ? VK_BLEND_FACTOR_ZERO
                                : blend == 3 ? VK_BLEND_FACTOR_ONE
                                             : VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA;
    color.colorBlendOp = color.alphaBlendOp = VK_BLEND_OP_ADD;
    // Match D3D11 blend descriptors: NonPremultiplied (alpha=1), Multiply (2), Additive (3).
    color.srcAlphaBlendFactor = blend == 2 ? VK_BLEND_FACTOR_ONE : VK_BLEND_FACTOR_SRC_ALPHA;
    color.dstAlphaBlendFactor = blend == 2   ? VK_BLEND_FACTOR_ZERO
                                : blend == 3 ? VK_BLEND_FACTOR_ONE
                                             : VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA;
    color.colorWriteMask = writeColor ? VK_COLOR_COMPONENT_R_BIT | VK_COLOR_COMPONENT_G_BIT |
                                            VK_COLOR_COMPONENT_B_BIT | VK_COLOR_COMPONENT_A_BIT
                                      : 0;
    VkPipelineColorBlendStateCreateInfo colors{VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO};
    colors.attachmentCount = 1;
    colors.pAttachments = &color;
    VkDynamicState states[] = {VK_DYNAMIC_STATE_VIEWPORT, VK_DYNAMIC_STATE_SCISSOR};
    VkPipelineDynamicStateCreateInfo dynamic{VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO};
    dynamic.dynamicStateCount = 2;
    dynamic.pDynamicStates = states;
    VkPipelineRenderingCreateInfo rendering{VK_STRUCTURE_TYPE_PIPELINE_RENDERING_CREATE_INFO};
    rendering.colorAttachmentCount = 1;
    rendering.pColorAttachmentFormats = &rgba;
    rendering.depthAttachmentFormat = withDepth ? depthFormat : VK_FORMAT_UNDEFINED;
    VkGraphicsPipelineCreateInfo p{VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO};
    p.pNext = &rendering;
    p.stageCount = 2;
    p.pStages = stages;
    p.pVertexInputState = &vertex;
    p.pInputAssemblyState = &assembly;
    p.pViewportState = &viewport;
    p.pRasterizationState = &raster;
    p.pMultisampleState = &multisample;
    p.pDepthStencilState = &depth;
    p.pColorBlendState = &colors;
    p.pDynamicState = &dynamic;
    p.layout = c.layout;
    VK(vkCreateGraphicsPipelines(c.dev, c.cache, 1, &p, nullptr, &c.pipes[key]));
    return c.pipes[key];
}
void bindPipeline(VkPipeline p) {
    if (c.bound.pipe != p) {
        flushMeshBatch();
        vkCmdBindPipeline(c.frames[c.frame].cmd, VK_PIPELINE_BIND_POINT_GRAPHICS, p);
        c.bound.pipe = p;
    }
}

// Passes. Viewports are flipped (negative height) so clip space keeps Direct3D's orientation.
void setViewport(float x, float y, float w, float h) {
    flushMeshBatch();
    VkViewport v{x, y + h, w, -h, 0, 1};
    vkCmdSetViewport(c.frames[c.frame].cmd, 0, 1, &v);
}
void drawBlit(const Tex &s, int blend, const float *rects, int n, bool multisampled) {
    auto cb = c.frames[c.frame].cmd;
    bindPipeline(pipeline(false, blend, multisampled));
    struct {
        float rect[16];
        U image;
    } pc;
    pc.image = U(s.slot);
    for (int i = 0; i < n; i++) {
        memcpy(pc.rect, rects + i * 16, sizeof pc.rect);
        vkCmdPushConstants(cb, c.layout, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof pc,
                           &pc);
        vkCmdDraw(cb, 4, 1, 0, 0);
    }
}
// CopyRect and pixel uploads write directly to the single-sample backbuffer.
// Expand it once before the next load, without resolving into the texture we sample.
void restoreMultisampleColor() {
    trace.restores++;
    auto cb = cmd();
    Barriers b;
    b.add(c.back, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
    b.add(c.ms, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, true);
    b.flush();
    VkRenderingAttachmentInfo col{VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO};
    col.imageView = c.ms.target;
    col.imageLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    col.loadOp = VK_ATTACHMENT_LOAD_OP_DONT_CARE;
    col.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
    VkRenderingInfo ri{VK_STRUCTURE_TYPE_RENDERING_INFO};
    ri.renderArea = {{0, 0}, {c.back.w, c.back.h}};
    ri.layerCount = 1;
    ri.colorAttachmentCount = 1;
    ri.pColorAttachments = &col;
    vkCmdBeginRendering(cb, &ri);
    setViewport(0, 0, float(c.back.w), float(c.back.h));
    VkRect2D scissor{{0, 0}, {c.back.w, c.back.h}};
    vkCmdSetScissor(cb, 0, 1, &scissor);
    constexpr float full[] = {0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 1, 1, 0, 0, 1, 1};
    drawBlit(c.back, 0, full, 1, true);
    vkCmdEndRendering(cb);
}
void begin(Tex *t, bool scene, bool clear = false, bool clearZ = false, VkClearColorValue color = {}) {
    if (!t)
        t = &c.back;
    if (c.inPass && c.target == t && c.scene == scene && !clear && !clearZ)
        return;
    endPass();
    auto cb = cmd();
    const bool resolve = t == &c.back && c.ms.image;
    if (resolve && !clear && c.msNeedsRestore)
        restoreMultisampleColor();
    if (resolve)
        c.msNeedsRestore = false;
    Tex *depth = t == &c.back ? &c.z : t->depth;
    const bool withDepth = (scene || clearZ) && depth && depth->image;
    if (c.buffersWritten) {
        memoryBarrier();
        c.buffersWritten = false;
    }
    c.buffersRead = true;
    // Attachments are written again by this pass: order it after every earlier access.
    Barriers b;
    b.add(resolve ? c.ms : *t, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, true);
    if (resolve)
        b.add(*t, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL, true);
    if (withDepth)
        b.add(*depth, VK_IMAGE_LAYOUT_DEPTH_ATTACHMENT_OPTIMAL, true);
    b.flush();
    VkRenderingAttachmentInfo col{VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO};
    col.imageView = resolve ? c.ms.target : t->target;
    col.imageLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    col.loadOp = clear ? VK_ATTACHMENT_LOAD_OP_CLEAR : VK_ATTACHMENT_LOAD_OP_LOAD;
    col.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
    col.clearValue.color = color;
    if (resolve) {
        col.resolveMode = VK_RESOLVE_MODE_AVERAGE_BIT;
        col.resolveImageView = t->target;
        col.resolveImageLayout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;
    }
    VkRenderingAttachmentInfo z{VK_STRUCTURE_TYPE_RENDERING_ATTACHMENT_INFO};
    if (withDepth) {
        z.imageView = depth->target;
        z.imageLayout = VK_IMAGE_LAYOUT_DEPTH_ATTACHMENT_OPTIMAL;
        z.loadOp = clearZ ? VK_ATTACHMENT_LOAD_OP_CLEAR : VK_ATTACHMENT_LOAD_OP_LOAD;
        z.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
        z.clearValue.depthStencil = {1, 0};
    }
    VkRenderingInfo ri{VK_STRUCTURE_TYPE_RENDERING_INFO};
    ri.renderArea = {{0, 0}, {t->w, t->h}};
    ri.layerCount = 1;
    ri.colorAttachmentCount = 1;
    ri.pColorAttachments = &col;
    ri.pDepthAttachment = withDepth ? &z : nullptr;
    vkCmdBeginRendering(cb, &ri);
    trace.passes++;
    c.inPass = true;
    c.target = t;
    c.scene = scene;
    c.passDepth = withDepth;
    if (scene)
        setViewport(c.view[0], c.view[1], c.view[2], c.view[3]);
    else
        setViewport(0, 0, float(t->w), float(t->h));
    VkRect2D scissor{{0, 0}, {t->w, t->h}};
    vkCmdSetScissor(cb, 0, 1, &scissor);
    t->dirty = t->levels > 1;
    t->changed = true;
}
// Sampled textures must be in the shader read layout, which can only change outside a pass.
void readable(Tex &t) {
    if (t.layout != VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL)
        transition(t, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
}
void mip(Tex &t) {
    if (!t.dirty)
        return;
    t.dirty = false;
    if (t.levels < 2)
        return;
    auto cb = cmd();
    endPass();
    trace.mips++;
    transition(t, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, true);
    for (U level = 1; level < t.levels; level++) {
        levelBarrier(t, level - 1, 1, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
        VkImageBlit r{};
        r.srcSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, level - 1, 0, 1};
        r.srcOffsets[1] = {int(std::max(1u, t.w >> (level - 1))), int(std::max(1u, t.h >> (level - 1))), 1};
        r.dstSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, level, 0, 1};
        r.dstOffsets[1] = {int(std::max(1u, t.w >> level)), int(std::max(1u, t.h >> level)), 1};
        vkCmdBlitImage(cb, t.image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, t.image,
                       VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &r, VK_FILTER_LINEAR);
    }
    levelBarrier(t, 0, t.levels - 1, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                 VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
    levelBarrier(t, t.levels - 1, 1, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                 VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL);
    t.layout = VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL;
}
void upload(Tex &t, U x, U y, U w, U h, const void *data, U layer = 0) {
    U n = w * h * 4;
    auto s = stage(n);
    memcpy(s.data, data, n);
    // Uploads may overlap the previous one, so each waits for it.
    transition(t, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, true);
    VkBufferImageCopy r{};
    r.bufferOffset = s.offset;
    r.imageSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, layer, 1};
    r.imageOffset = {int(x), int(y), 0};
    r.imageExtent = {w, h, 1};
    vkCmdCopyBufferToImage(cmd(), s.buffer, t.image, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &r);
    t.dirty = t.levels > 1;
    t.changed = true;
    if (&t == &c.back && c.ms.image)
        c.msNeedsRestore = true;
    uploaded(n);
}
void copyImage(Tex &s, U sx, U sy, Tex &d, U dx, U dy, U w, U h, U layer = 0) {
    Barriers b;
    b.add(s, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
    b.add(d, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, true);
    auto cb = cmd();
    endPass();
    b.flush();
    VkImageCopy r{};
    r.srcSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
    r.srcOffset = {int(sx), int(sy), 0};
    r.dstSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, layer, 1};
    r.dstOffset = {int(dx), int(dy), 0};
    r.extent = {w, h, 1};
    vkCmdCopyImage(cb, s.image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, d.image, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                   1, &r);
}
void syncCube(Tex &cube) {
    for (U face = 0; face < 6; face++) {
        auto f = cube.faces[face];
        if (!f || !f->changed)
            continue;
        copyImage(*f, 0, 0, cube, 0, 0, cube.w, cube.h, face);
        f->changed = false;
    }
}

// Meshes.
Span allocate(Pool &p, U n) {
    for (U k = 0; k < p.chunks.size(); k++) {
        auto &free = p.chunks[k].free;
        for (auto it = free.begin(); it != free.end(); ++it)
            if (it->second >= n) {
                Span s{k, it->first, n};
                it->first += n;
                if (!(it->second -= n))
                    free.erase(it);
                return s;
            }
    }
    U size = std::max(n, p.chunkElements);
    if (size > UINT32_MAX / p.stride)
        throw std::runtime_error("mesh too large");
    p.chunks.push_back({makeBuffer(Size(size) * p.stride, p.usage | VK_BUFFER_USAGE_TRANSFER_DST_BIT,
                                   VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT),
                        {}});
    if (size > n)
        p.chunks.back().free.push_back({n, size - n});
    return {U(p.chunks.size() - 1), 0, n};
}
void deallocate(Pool &p, Span s) {
    auto &free = p.chunks[s.chunk].free;
    auto it = free.insert(std::lower_bound(free.begin(), free.end(), std::make_pair(s.offset, 0u)),
                          {s.offset, s.length});
    if (it + 1 != free.end() && it->first + it->second == (it + 1)->first) {
        it->second += (it + 1)->second;
        free.erase(it + 1);
    }
    if (it != free.begin() && (it - 1)->first + (it - 1)->second == it->first) {
        (it - 1)->second += it->second;
        free.erase(it);
    }
}
void putPooled(Pool &p, Span s, const void *data, U count) {
    Size n = Size(count) * p.stride;
    auto staged = stage(n);
    memcpy(staged.data, data, n);
    VkBufferCopy r{staged.offset, Size(s.offset) * p.stride, n};
    vkCmdCopyBuffer(cmd(), staged.buffer, p.chunks[s.chunk].buffer.buffer, 1, &r);
    c.buffersWritten = true;
}
void bindVertices(VkBuffer v, Size vOffset, VkBuffer i, Size iOffset) {
    auto cb = c.frames[c.frame].cmd;
    if (c.bound.v != v || c.bound.vOffset != vOffset) {
        flushMeshBatch();
        vkCmdBindVertexBuffers(cb, 0, 1, &v, &vOffset);
        c.bound.v = v;
        c.bound.vOffset = vOffset;
    }
    if (c.bound.i != i || c.bound.iOffset != iOffset) {
        flushMeshBatch();
        vkCmdBindIndexBuffer(cb, i, iOffset, VK_INDEX_TYPE_UINT32);
        c.bound.i = i;
        c.bound.iOffset = iOffset;
    }
}

// Presentation.
// A held image is dropped with its swapchain, once its acquire fence no longer refers to it.
void releaseHeld() {
    if (c.held)
        vkWaitForFences(c.dev, 1, &c.acquireFence, VK_TRUE, 1000000000);
    c.held = false;
}
void destroySwapchain() {
    releaseHeld();
    for (auto s : c.rendered)
        vkDestroySemaphore(c.dev, s, nullptr);
    c.rendered.clear();
    c.swapImages.clear();
    if (c.swapchain)
        vkDestroySwapchainKHR(c.dev, c.swapchain, nullptr);
    c.swapchain = VK_NULL_HANDLE;
}
void createSwapchain() {
    VkSurfaceCapabilitiesKHR caps;
    VK(vkGetPhysicalDeviceSurfaceCapabilitiesKHR(c.gpu, c.surface, &caps));
    VkExtent2D extent = caps.currentExtent;
    if (extent.width == UINT32_MAX) {
        int w = 0, h = 0;
        SDL_GetWindowSizeInPixels(c.win, &w, &h);
        extent = {std::clamp(U(w), caps.minImageExtent.width, caps.maxImageExtent.width),
                  std::clamp(U(h), caps.minImageExtent.height, caps.maxImageExtent.height)};
    }
    if (!extent.width || !extent.height) {
        c.minimized = true;
        return; // minimized: try again on a later flip
    }
    if (!(caps.supportedUsageFlags & VK_IMAGE_USAGE_TRANSFER_DST_BIT))
        throw std::runtime_error("the Vulkan swapchain does not accept transfers");
    U count = 0;
    VK(vkGetPhysicalDeviceSurfaceFormatsKHR(c.gpu, c.surface, &count, nullptr));
    std::vector<VkSurfaceFormatKHR> formats(count);
    VK(vkGetPhysicalDeviceSurfaceFormatsKHR(c.gpu, c.surface, &count, formats.data()));
    VkSurfaceFormatKHR format{VK_FORMAT_UNDEFINED, VK_COLOR_SPACE_SRGB_NONLINEAR_KHR};
    for (auto want : {VK_FORMAT_B8G8R8A8_UNORM, VK_FORMAT_R8G8B8A8_UNORM})
        for (auto f : formats)
            if (format.format == VK_FORMAT_UNDEFINED && f.format == want &&
                f.colorSpace == VK_COLOR_SPACE_SRGB_NONLINEAR_KHR)
                format = f;
    if (format.format == VK_FORMAT_UNDEFINED)
        format = formats.at(0);
    VK(vkGetPhysicalDeviceSurfacePresentModesKHR(c.gpu, c.surface, &count, nullptr));
    std::vector<VkPresentModeKHR> modes(count);
    VK(vkGetPhysicalDeviceSurfacePresentModesKHR(c.gpu, c.surface, &count, modes.data()));
    auto has = [&](VkPresentModeKHR m) { return std::find(modes.begin(), modes.end(), m) != modes.end(); };
    VkPresentModeKHR mode = VK_PRESENT_MODE_FIFO_KHR;
    if (!c.vsync)
        mode = has(VK_PRESENT_MODE_MAILBOX_KHR)     ? VK_PRESENT_MODE_MAILBOX_KHR
               : has(VK_PRESENT_MODE_IMMEDIATE_KHR) ? VK_PRESENT_MODE_IMMEDIATE_KHR
                                                    : VK_PRESENT_MODE_FIFO_KHR;
    U images = std::max(caps.minImageCount + 1, mode == VK_PRESENT_MODE_MAILBOX_KHR ? 3u : 2u);
    if (caps.maxImageCount)
        images = std::min(images, caps.maxImageCount);
    VkSwapchainCreateInfoKHR ci{VK_STRUCTURE_TYPE_SWAPCHAIN_CREATE_INFO_KHR};
    ci.surface = c.surface;
    ci.minImageCount = images;
    ci.imageFormat = format.format;
    ci.imageColorSpace = format.colorSpace;
    ci.imageExtent = extent;
    ci.imageArrayLayers = 1;
    ci.imageUsage = VK_IMAGE_USAGE_TRANSFER_DST_BIT;
    ci.imageSharingMode = VK_SHARING_MODE_EXCLUSIVE;
    ci.preTransform = caps.currentTransform;
    ci.compositeAlpha = VK_COMPOSITE_ALPHA_OPAQUE_BIT_KHR;
    if (!(caps.supportedCompositeAlpha & ci.compositeAlpha))
        ci.compositeAlpha = VkCompositeAlphaFlagBitsKHR(caps.supportedCompositeAlpha & (~caps.supportedCompositeAlpha + 1));
    ci.presentMode = mode;
    ci.clipped = VK_TRUE;
    ci.oldSwapchain = c.swapchain;
    releaseHeld();
    VK(vkDeviceWaitIdle(c.dev));
    VkSwapchainKHR swapchain;
    VK(vkCreateSwapchainKHR(c.dev, &ci, nullptr, &swapchain));
    destroySwapchain();
    c.swapchain = swapchain;
    c.swapFormat = format.format;
    c.extent = extent;
    c.presentMode = mode;
    VK(vkGetSwapchainImagesKHR(c.dev, swapchain, &count, nullptr));
    c.swapImages.resize(count);
    VK(vkGetSwapchainImagesKHR(c.dev, swapchain, &count, c.swapImages.data()));
    for (U i = 0; i < count; i++) {
        VkSemaphoreCreateInfo si{VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
        VkSemaphore s;
        VK(vkCreateSemaphore(c.dev, &si, nullptr, &s));
        c.rendered.push_back(s);
    }
    c.swapDirty = false;
    c.minimized = false;
    if (trace.on)
        fprintf(stderr, "Blitz3DCS vk: swapchain %ux%u vsync=%d mode=%d images=%u\n", extent.width, extent.height,
                int(c.vsync), int(mode), count);
}
void blitToSwapchain(U index) {
    auto cb = cmd();
    endPass();
    transition(c.back, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
    VkImageMemoryBarrier2 b{VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER_2};
    b.srcStageMask = b.dstStageMask = VK_PIPELINE_STAGE_2_BLIT_BIT;
    b.dstAccessMask = VK_ACCESS_2_TRANSFER_WRITE_BIT;
    b.oldLayout = VK_IMAGE_LAYOUT_UNDEFINED;
    b.newLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
    b.srcQueueFamilyIndex = b.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
    b.image = c.swapImages[index];
    b.subresourceRange = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1};
    VkDependencyInfo d{VK_STRUCTURE_TYPE_DEPENDENCY_INFO};
    d.imageMemoryBarrierCount = 1;
    d.pImageMemoryBarriers = &b;
    vkCmdPipelineBarrier2(cb, &d);
    VkImageBlit r{};
    r.srcSubresource = r.dstSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
    r.srcOffsets[1] = {int(c.back.w), int(c.back.h), 1};
    r.dstOffsets[1] = {int(c.extent.width), int(c.extent.height), 1};
    vkCmdBlitImage(cb, c.back.image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, b.image,
                   VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &r, VK_FILTER_LINEAR);
    b.srcAccessMask = VK_ACCESS_2_TRANSFER_WRITE_BIT;
    b.dstStageMask = VK_PIPELINE_STAGE_2_NONE;
    b.dstAccessMask = 0;
    b.oldLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
    b.newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
    vkCmdPipelineBarrier2(cb, &d);
}

// Device setup.
VKAPI_ATTR VkBool32 VKAPI_CALL validationMessage(VkDebugUtilsMessageSeverityFlagBitsEXT severity,
                                                 VkDebugUtilsMessageTypeFlagsEXT,
                                                 const VkDebugUtilsMessengerCallbackDataEXT *data, void *) {
    if (severity & VK_DEBUG_UTILS_MESSAGE_SEVERITY_ERROR_BIT_EXT)
        valErrors.fetch_add(1, std::memory_order_relaxed);
    else if (severity & VK_DEBUG_UTILS_MESSAGE_SEVERITY_WARNING_BIT_EXT)
        valWarnings.fetch_add(1, std::memory_order_relaxed);
    const char *label = (severity & VK_DEBUG_UTILS_MESSAGE_SEVERITY_ERROR_BIT_EXT)     ? "ERROR"
                        : (severity & VK_DEBUG_UTILS_MESSAGE_SEVERITY_WARNING_BIT_EXT) ? "WARN"
                                                                                       : "INFO";
    const char *id = data->pMessageIdName ? data->pMessageIdName : "unknown";
    fprintf(stderr, "Blitz3DCS vk validation [%s] %s: %s\n", label, id, data->pMessage ? data->pMessage : "");
    return VK_FALSE;
}
void openInstance() {
    if (!SDL_Vulkan_LoadLibrary(nullptr))
        throw std::runtime_error(SDL_GetError());
    c.loaded = true;
    auto gipa = reinterpret_cast<PFN_vkGetInstanceProcAddr>(SDL_Vulkan_GetVkGetInstanceProcAddr());
    if (!gipa)
        throw std::runtime_error(SDL_GetError());
#define LOAD_GLOBAL(name) name = reinterpret_cast<PFN_##name>(gipa(nullptr, #name));
    VK_GLOBAL(LOAD_GLOBAL)
#undef LOAD_GLOBAL
    U count = 0;
    auto sdlExtensions = SDL_Vulkan_GetInstanceExtensions(&count);
    if (!sdlExtensions)
        throw std::runtime_error(SDL_GetError());
    std::vector<const char *> extensions(sdlExtensions, sdlExtensions + count), layers;
    bool syncValidation = false;
    VkValidationFeatureEnableEXT enabledFeatures[] = {VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT};
    VkValidationFeaturesEXT validationFeatures{VK_STRUCTURE_TYPE_VALIDATION_FEATURES_EXT};
    validationFeatures.enabledValidationFeatureCount = 1;
    validationFeatures.pEnabledValidationFeatures = enabledFeatures;
    // BLITZCS_VK_DEBUG=1 enables Khronos validation (+ sync validation when supported).
    const char *dbgEnv = SDL_getenv("BLITZCS_VK_DEBUG");
    const char *strictEnv = SDL_getenv("BLITZCS_VK_VALIDATION_STRICT");
    bool strictValidation = strictEnv && !strcmp(strictEnv, "1");
    if (strictValidation || (dbgEnv && dbgEnv[0] && strcmp(dbgEnv, "0") != 0)) {
        VK(vkEnumerateInstanceLayerProperties(&count, nullptr));
        std::vector<VkLayerProperties> available(count);
        VK(vkEnumerateInstanceLayerProperties(&count, available.data()));
        bool hasValidationLayer = false;
        for (auto &l : available)
            if (!strcmp(l.layerName, "VK_LAYER_KHRONOS_validation"))
                hasValidationLayer = true;
        if (hasValidationLayer) {
            layers.push_back("VK_LAYER_KHRONOS_validation");
            extensions.push_back(VK_EXT_DEBUG_UTILS_EXTENSION_NAME);
            auto hasExt = [&](const char *layerName, const char *extName) {
                U ec = 0;
                if (vkEnumerateInstanceExtensionProperties(layerName, &ec, nullptr) != VK_SUCCESS || !ec)
                    return false;
                std::vector<VkExtensionProperties> ep(ec);
                if (vkEnumerateInstanceExtensionProperties(layerName, &ec, ep.data()) != VK_SUCCESS)
                    return false;
                for (auto &e : ep)
                    if (!strcmp(e.extensionName, extName))
                        return true;
                return false;
            };
            if (hasExt(nullptr, VK_EXT_VALIDATION_FEATURES_EXTENSION_NAME) ||
                hasExt("VK_LAYER_KHRONOS_validation", VK_EXT_VALIDATION_FEATURES_EXTENSION_NAME)) {
                extensions.push_back(VK_EXT_VALIDATION_FEATURES_EXTENSION_NAME);
                syncValidation = true;
            }
            c.validationMode = syncValidation ? 2 : 1;
        } else {
            fprintf(stderr, "Blitz3DCS vk: validation layer not installed\n");
        }
    }
    if (strictValidation && !syncValidation)
        throw std::runtime_error("Vulkan synchronization validation is required but unavailable");
    VkApplicationInfo app{VK_STRUCTURE_TYPE_APPLICATION_INFO};
    app.pApplicationName = app.pEngineName = "Blitz3DCS";
    app.apiVersion = VK_API_VERSION_1_3;
    VkDebugUtilsMessengerCreateInfoEXT mi{VK_STRUCTURE_TYPE_DEBUG_UTILS_MESSENGER_CREATE_INFO_EXT};
    mi.messageSeverity = VK_DEBUG_UTILS_MESSAGE_SEVERITY_WARNING_BIT_EXT | VK_DEBUG_UTILS_MESSAGE_SEVERITY_ERROR_BIT_EXT;
    mi.messageType = VK_DEBUG_UTILS_MESSAGE_TYPE_GENERAL_BIT_EXT | VK_DEBUG_UTILS_MESSAGE_TYPE_VALIDATION_BIT_EXT |
                     VK_DEBUG_UTILS_MESSAGE_TYPE_PERFORMANCE_BIT_EXT;
    mi.pfnUserCallback = validationMessage;
    mi.pNext = syncValidation ? &validationFeatures : nullptr;
    VkInstanceCreateInfo ci{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};
    ci.pNext = layers.empty() ? nullptr : &mi;
    ci.pApplicationInfo = &app;
    ci.enabledLayerCount = U(layers.size());
    ci.ppEnabledLayerNames = layers.data();
    ci.enabledExtensionCount = U(extensions.size());
    ci.ppEnabledExtensionNames = extensions.data();
    VK(vkCreateInstance(&ci, nullptr, &c.instance));
#define LOAD_INSTANCE(name) name = reinterpret_cast<PFN_##name>(gipa(c.instance, #name));
    VK_INSTANCE(LOAD_INSTANCE)
#undef LOAD_INSTANCE
    if (!layers.empty() && vkCreateDebugUtilsMessengerEXT) {
        mi.pNext = nullptr;
        VK(vkCreateDebugUtilsMessengerEXT(c.instance, &mi, nullptr, &c.messenger));
    }
    if (!SDL_Vulkan_CreateSurface(c.win, c.instance, nullptr, &c.surface))
        throw std::runtime_error(SDL_GetError());
}
struct Features {
    VkPhysicalDeviceVulkan13Features v13{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_3_FEATURES};
    VkPhysicalDeviceVulkan12Features v12{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_FEATURES};
    VkPhysicalDeviceFeatures2 core{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2};
    Features() {
        core.pNext = &v12;
        v12.pNext = &v13;
    }
    Features(const Features &) = delete;
};
// Why a device cannot run the renderer, or nullptr when it can.
const char *unsuitable(VkPhysicalDevice gpu, U &family) {
    VkPhysicalDeviceProperties p;
    vkGetPhysicalDeviceProperties(gpu, &p);
    if (p.apiVersion < VK_API_VERSION_1_3)
        return "Vulkan 1.3 is required";
    U count = 0;
    vkEnumerateDeviceExtensionProperties(gpu, nullptr, &count, nullptr);
    std::vector<VkExtensionProperties> extensions(count);
    vkEnumerateDeviceExtensionProperties(gpu, nullptr, &count, extensions.data());
    if (std::none_of(extensions.begin(), extensions.end(),
                     [](auto &e) { return !strcmp(e.extensionName, VK_KHR_SWAPCHAIN_EXTENSION_NAME); }))
        return "no swapchain support";
    Features f;
    vkGetPhysicalDeviceFeatures2(gpu, &f.core);
    if (!f.v13.dynamicRendering || !f.v13.synchronization2 || !f.v12.descriptorBindingPartiallyBound ||
        !f.v12.descriptorBindingSampledImageUpdateAfterBind || !f.v12.descriptorBindingUpdateUnusedWhilePending ||
        !f.core.features.shaderSampledImageArrayDynamicIndexing)
        return "missing descriptor indexing or dynamic rendering features";
    VkPhysicalDeviceVulkan12Properties p12{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_VULKAN_1_2_PROPERTIES};
    VkPhysicalDeviceProperties2 p2{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2, &p12};
    vkGetPhysicalDeviceProperties2(gpu, &p2);
    if (p12.maxPerStageDescriptorUpdateAfterBindSampledImages < maxImages + maxCubes ||
        p12.maxDescriptorSetUpdateAfterBindSampledImages < maxImages + maxCubes)
        return "the texture table is too large for this device";
    vkGetPhysicalDeviceQueueFamilyProperties(gpu, &count, nullptr);
    std::vector<VkQueueFamilyProperties> families(count);
    vkGetPhysicalDeviceQueueFamilyProperties(gpu, &count, families.data());
    for (U i = 0; i < count; i++) {
        VkBool32 present = VK_FALSE;
        vkGetPhysicalDeviceSurfaceSupportKHR(gpu, i, c.surface, &present);
        if ((families[i].queueFlags & VK_QUEUE_GRAPHICS_BIT) && present) {
            family = i;
            return nullptr;
        }
    }
    return "no queue can render and present to the window";
}
void openDevice() {
    U count = 0;
    VK(vkEnumeratePhysicalDevices(c.instance, &count, nullptr));
    std::vector<VkPhysicalDevice> gpus(count);
    VK(vkEnumeratePhysicalDevices(c.instance, &count, gpus.data()));
    int best = -1;
    std::string reasons;
    for (auto gpu : gpus) {
        U family;
        VkPhysicalDeviceProperties p;
        vkGetPhysicalDeviceProperties(gpu, &p);
        if (auto why = unsuitable(gpu, family)) {
            reasons += std::string(" ") + p.deviceName + ": " + why + ".";
            continue;
        }
        int score = p.deviceType == VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU     ? 3
                    : p.deviceType == VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU ? 2
                    : p.deviceType == VK_PHYSICAL_DEVICE_TYPE_CPU            ? 0
                                                                             : 1;
        if (score > best) {
            best = score;
            c.gpu = gpu;
            c.family = family;
        }
    }
    if (!c.gpu)
        throw std::runtime_error("no Vulkan device can run Blitz3DCS." + reasons);
    Features supported;
    vkGetPhysicalDeviceFeatures2(c.gpu, &supported.core);
    Features f;
    f.core.features.shaderSampledImageArrayDynamicIndexing = VK_TRUE;
    f.core.features.fillModeNonSolid = supported.core.features.fillModeNonSolid;
    c.fillModeNonSolid = supported.core.features.fillModeNonSolid;
    f.v12.descriptorBindingPartiallyBound = VK_TRUE;
    f.v12.descriptorBindingSampledImageUpdateAfterBind = VK_TRUE;
    f.v12.descriptorBindingUpdateUnusedWhilePending = VK_TRUE;
    f.v13.dynamicRendering = VK_TRUE;
    f.v13.synchronization2 = VK_TRUE;
    float priority = 1;
    VkDeviceQueueCreateInfo qi{VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO};
    qi.queueFamilyIndex = c.family;
    qi.queueCount = 1;
    qi.pQueuePriorities = &priority;
    std::vector<const char *> extensions{VK_KHR_SWAPCHAIN_EXTENSION_NAME};
    U devExtCount = 0;
    if (vkEnumerateDeviceExtensionProperties(c.gpu, nullptr, &devExtCount, nullptr) == VK_SUCCESS && devExtCount) {
        std::vector<VkExtensionProperties> devExts(devExtCount);
        if (vkEnumerateDeviceExtensionProperties(c.gpu, nullptr, &devExtCount, devExts.data()) == VK_SUCCESS) {
            for (auto &e : devExts) {
                if (!strcmp(e.extensionName, VK_EXT_MEMORY_BUDGET_EXTENSION_NAME)) {
                    extensions.push_back(VK_EXT_MEMORY_BUDGET_EXTENSION_NAME);
                    c.memoryBudget = true;
                }
            }
        }
    }
    VkDeviceCreateInfo di{VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO};
    di.pNext = &f.core;
    di.queueCreateInfoCount = 1;
    di.pQueueCreateInfos = &qi;
    di.enabledExtensionCount = U(extensions.size());
    di.ppEnabledExtensionNames = extensions.data();
    VK(vkCreateDevice(c.gpu, &di, nullptr, &c.dev));
#define LOAD_DEVICE(name)                                                                                  \
    if (!(name = reinterpret_cast<PFN_##name>(vkGetDeviceProcAddr(c.dev, #name))))                         \
        throw std::runtime_error("Vulkan function " #name " is unavailable");
    VK_DEVICE(LOAD_DEVICE)
#undef LOAD_DEVICE
    vkGetDeviceQueue(c.dev, c.family, 0, &c.queue);
    vkGetPhysicalDeviceMemoryProperties(c.gpu, &c.memory);
    VkPhysicalDeviceProperties p;
    vkGetPhysicalDeviceProperties(c.gpu, &p);
    c.limits = p.limits;
    fprintf(stderr, "Blitz3DCS: vulkan / %s / ", p.deviceName);
}
template <size_t N> VkShaderModule shader(const unsigned char (&code)[N]) {
    VkShaderModuleCreateInfo si{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO};
    si.codeSize = N;
    si.pCode = reinterpret_cast<const U *>(code);
    VkShaderModule m;
    VK(vkCreateShaderModule(c.dev, &si, nullptr, &m));
    return m;
}
void createLayouts() {
    for (int i = 0; i < 4; i++) {
        VkSamplerCreateInfo si{VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO};
        si.magFilter = si.minFilter = VK_FILTER_LINEAR;
        si.mipmapMode = VK_SAMPLER_MIPMAP_MODE_LINEAR;
        si.addressModeU = (i & 1) ? VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE : VK_SAMPLER_ADDRESS_MODE_REPEAT;
        si.addressModeV = (i & 2) ? VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE : VK_SAMPLER_ADDRESS_MODE_REPEAT;
        si.addressModeW = VK_SAMPLER_ADDRESS_MODE_REPEAT;
        // BLITZCS_VK_NOMIP=1 samples only the base level, to isolate mipmap problems.
        const char *noMips = SDL_getenv("BLITZCS_VK_NOMIP");
        si.maxLod = noMips && !strcmp(noMips, "1") ? 0 : VK_LOD_CLAMP_NONE;
        VK(vkCreateSampler(c.dev, &si, nullptr, &c.samplers[i]));
    }
    VkDescriptorSetLayoutBinding records[] = {
        {0, VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 1, VK_SHADER_STAGE_VERTEX_BIT, nullptr},
        {1, VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 1, VK_SHADER_STAGE_FRAGMENT_BIT, nullptr}};
    VkDescriptorSetLayoutCreateInfo li{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO};
    li.bindingCount = 2;
    li.pBindings = records;
    VK(vkCreateDescriptorSetLayout(c.dev, &li, nullptr, &c.recordLayout));
    VkDescriptorSetLayoutBinding table[] = {
        {0, VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, maxImages, VK_SHADER_STAGE_FRAGMENT_BIT, nullptr},
        {1, VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, maxCubes, VK_SHADER_STAGE_FRAGMENT_BIT, nullptr},
        {2, VK_DESCRIPTOR_TYPE_SAMPLER, 4, VK_SHADER_STAGE_FRAGMENT_BIT, c.samplers}};
    // Unused entries stay unwritten, and new textures are written while earlier frames are in flight.
    VkDescriptorBindingFlags tableFlags[] = {VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT |
                                                 VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT |
                                                 VK_DESCRIPTOR_BINDING_UPDATE_UNUSED_WHILE_PENDING_BIT,
                                             VK_DESCRIPTOR_BINDING_PARTIALLY_BOUND_BIT |
                                                 VK_DESCRIPTOR_BINDING_UPDATE_AFTER_BIND_BIT |
                                                 VK_DESCRIPTOR_BINDING_UPDATE_UNUSED_WHILE_PENDING_BIT,
                                             0};
    VkDescriptorSetLayoutBindingFlagsCreateInfo flags{
        VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_BINDING_FLAGS_CREATE_INFO};
    flags.bindingCount = 3;
    flags.pBindingFlags = tableFlags;
    li.pNext = &flags;
    li.flags = VK_DESCRIPTOR_SET_LAYOUT_CREATE_UPDATE_AFTER_BIND_POOL_BIT;
    li.bindingCount = 3;
    li.pBindings = table;
    VK(vkCreateDescriptorSetLayout(c.dev, &li, nullptr, &c.textureLayout));
    VkDescriptorSetLayout sets[] = {c.recordLayout, c.textureLayout};
    VkPushConstantRange push{VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0, 80};
    VkPipelineLayoutCreateInfo pi{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO};
    pi.setLayoutCount = 2;
    pi.pSetLayouts = sets;
    pi.pushConstantRangeCount = 1;
    pi.pPushConstantRanges = &push;
    VK(vkCreatePipelineLayout(c.dev, &pi, nullptr, &c.layout));
    VkDescriptorPoolSize recordSizes{VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 2 * 32 * frameCount};
    VkDescriptorPoolCreateInfo pool{VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO};
    pool.flags = VK_DESCRIPTOR_POOL_CREATE_FREE_DESCRIPTOR_SET_BIT;
    pool.maxSets = 32 * frameCount;
    pool.poolSizeCount = 1;
    pool.pPoolSizes = &recordSizes;
    VK(vkCreateDescriptorPool(c.dev, &pool, nullptr, &c.recordPool));
    VkDescriptorPoolSize tableSizes[] = {{VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, maxImages + maxCubes},
                                         {VK_DESCRIPTOR_TYPE_SAMPLER, 4}};
    pool.flags = VK_DESCRIPTOR_POOL_CREATE_UPDATE_AFTER_BIND_BIT;
    pool.maxSets = 1;
    pool.poolSizeCount = 2;
    pool.pPoolSizes = tableSizes;
    VK(vkCreateDescriptorPool(c.dev, &pool, nullptr, &c.texturePool));
    VkDescriptorSetAllocateInfo ai{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO};
    ai.descriptorPool = c.texturePool;
    ai.descriptorSetCount = 1;
    ai.pSetLayouts = &c.textureLayout;
    VK(vkAllocateDescriptorSets(c.dev, &ai, &c.textures));
    c.shaders[0] = shader(mesh_vert);
    c.shaders[1] = shader(mesh_frag);
    c.shaders[2] = shader(blit_vert);
    c.shaders[3] = shader(blit_frag);
    VkPipelineCacheCreateInfo ci{VK_STRUCTURE_TYPE_PIPELINE_CACHE_CREATE_INFO};
    VK(vkCreatePipelineCache(c.dev, &ci, nullptr, &c.cache));
    for (auto &f : c.frames) {
        VkCommandPoolCreateInfo pci{VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO};
        pci.flags = VK_COMMAND_POOL_CREATE_TRANSIENT_BIT;
        pci.queueFamilyIndex = c.family;
        VK(vkCreateCommandPool(c.dev, &pci, nullptr, &f.pool));
        VkCommandBufferAllocateInfo cai{VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO};
        cai.commandPool = f.pool;
        cai.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
        cai.commandBufferCount = 1;
        VK(vkAllocateCommandBuffers(c.dev, &cai, &f.cmd));
        VkFenceCreateInfo fi{VK_STRUCTURE_TYPE_FENCE_CREATE_INFO};
        VK(vkCreateFence(c.dev, &fi, nullptr, &f.fence));
        VkSemaphoreCreateInfo si{VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO};
        VK(vkCreateSemaphore(c.dev, &si, nullptr, &f.acquired));
    }
    VkFenceCreateInfo fi{VK_STRUCTURE_TYPE_FENCE_CREATE_INFO};
    VK(vkCreateFence(c.dev, &fi, nullptr, &c.acquireFence));
}
} // namespace

extern "C" {
int vk_wait_vblank() {
#ifdef _WIN32
    auto hwnd = static_cast<HWND>(SDL_GetPointerProperty(SDL_GetWindowProperties(c.win),
                                                        SDL_PROP_WINDOW_WIN32_HWND_POINTER, nullptr));
    auto monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    using Microsoft::WRL::ComPtr;
    ComPtr<IDXGIFactory1> factory;
    if (monitor && SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(factory.GetAddressOf())))) {
        for (UINT i = 0;; i++) {
            ComPtr<IDXGIAdapter1> adapter;
            if (FAILED(factory->EnumAdapters1(i, adapter.GetAddressOf())))
                break;
            for (UINT j = 0;; j++) {
                ComPtr<IDXGIOutput> output;
                if (FAILED(adapter->EnumOutputs(j, output.GetAddressOf())))
                    break;
                DXGI_OUTPUT_DESC desc{};
                if (SUCCEEDED(output->GetDesc(&desc)) && desc.Monitor == monitor &&
                    SUCCEEDED(output->WaitForVBlank()))
                    return 1;
            }
        }
    }
    // Sessions without an enumerated DXGI output can still synchronize with the compositor.
    if (FAILED(DwmFlush())) {
        SDL_SetError("Unable to wait for the Windows display or compositor");
        return 0;
    }
#endif
    return 1;
}
int vk_device_lost() { return deviceLostState ? 1 : 0; }
int vk_validation_active() { return c.validationMode; }
void vk_validation_counts(int *errors, int *warnings) {
    if (errors)
        *errors = valErrors.load(std::memory_order_relaxed);
    if (warnings)
        *warnings = valWarnings.load(std::memory_order_relaxed);
}
void vk_validation_reset() {
    valErrors.store(0, std::memory_order_relaxed);
    valWarnings.store(0, std::memory_order_relaxed);
}
int vk_vram(Uint64 *total, Uint64 *budget, Uint64 *usage) {
    if (!c.gpu)
        return 0;
    VkPhysicalDeviceMemoryBudgetPropertiesEXT mb{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_BUDGET_PROPERTIES_EXT};
    VkPhysicalDeviceMemoryProperties2 mp2{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MEMORY_PROPERTIES_2};
    if (c.memoryBudget)
        mp2.pNext = &mb;
    vkGetPhysicalDeviceMemoryProperties2(c.gpu, &mp2);
    Uint64 totalLocal = 0, budgetLocal = 0, usageLocal = 0;
    for (U i = 0; i < mp2.memoryProperties.memoryHeapCount; i++) {
        if (!(mp2.memoryProperties.memoryHeaps[i].flags & VK_MEMORY_HEAP_DEVICE_LOCAL_BIT))
            continue;
        totalLocal += mp2.memoryProperties.memoryHeaps[i].size;
        if (c.memoryBudget) {
            budgetLocal += mb.heapBudget[i];
            usageLocal += mb.heapUsage[i];
        }
    }
    if (!c.memoryBudget || budgetLocal == 0)
        budgetLocal = totalLocal;
    if (total)
        *total = totalLocal;
    if (budget)
        *budget = budgetLocal;
    if (usage)
        *usage = usageLocal;
    return 1;
}
const char *vk_error() { return SDL_GetError(); }
void vk_swapchain_extent(U *width, U *height) {
    *width = c.extent.width;
    *height = c.extent.height;
}
void vk_close() {
    if (c.dev) {
        vkDeviceWaitIdle(c.dev);
        for (auto &f : c.frames) {
            collect(f);
            for (auto &b : f.staging)
                destroyNow(b);
            destroyNow(f.scenes);
            destroyNow(f.materials);
            if (f.pool)
                vkDestroyCommandPool(c.dev, f.pool, nullptr);
            if (f.fence)
                vkDestroyFence(c.dev, f.fence, nullptr);
            if (f.acquired)
                vkDestroySemaphore(c.dev, f.acquired, nullptr);
        }
        for (auto t : {&c.back, &c.z, &c.ms, &c.white, &c.whiteCube})
            destroyNow(*t);
        for (auto pool : {&c.vertices, &c.indices})
            for (auto &chunk : pool->chunks)
                destroyNow(chunk.buffer);
        for (auto p : c.pipes)
            if (p)
                vkDestroyPipeline(c.dev, p, nullptr);
        if (c.cache)
            vkDestroyPipelineCache(c.dev, c.cache, nullptr);
        for (auto s : c.shaders)
            if (s)
                vkDestroyShaderModule(c.dev, s, nullptr);
        if (c.layout)
            vkDestroyPipelineLayout(c.dev, c.layout, nullptr);
        if (c.recordPool)
            vkDestroyDescriptorPool(c.dev, c.recordPool, nullptr);
        if (c.texturePool)
            vkDestroyDescriptorPool(c.dev, c.texturePool, nullptr);
        for (auto l : {c.recordLayout, c.textureLayout})
            if (l)
                vkDestroyDescriptorSetLayout(c.dev, l, nullptr);
        for (auto s : c.samplers)
            if (s)
                vkDestroySampler(c.dev, s, nullptr);
        destroySwapchain();
        if (c.acquireFence)
            vkDestroyFence(c.dev, c.acquireFence, nullptr);
        for (auto b : c.blocks) {
            vkFreeMemory(c.dev, b->memory, nullptr);
            delete b;
        }
        vkDestroyDevice(c.dev, nullptr);
    }
    if (c.surface)
        SDL_Vulkan_DestroySurface(c.instance, c.surface, nullptr);
    if (c.messenger)
        vkDestroyDebugUtilsMessengerEXT(c.instance, c.messenger, nullptr);
    if (c.instance)
        vkDestroyInstance(c.instance, nullptr);
    if (c.loaded)
        SDL_Vulkan_UnloadLibrary();
    c = Context{};
}
int vk_open(SDL_Window *window, U w, U h) try {
    deviceLostState = false;
    vk_validation_reset();
    c.win = window;
    openInstance();
    openDevice();
    fprintf(stderr, "%ux%u\n", w, h);
    createLayouts();
    c.view[2] = float(w);
    c.view[3] = float(h);
    c.back = makeTexture(w, h, 1, Color);
    c.z = makeTexture(w, h, 1, Depth);
    c.white = makeTexture(1, 1, 1, Color);
    c.whiteCube = makeTexture(1, 1, 1, Cube);
    U white = 0xffffffff;
    upload(c.white, 0, 0, 1, 1, &white);
    for (U face = 0; face < 6; face++)
        upload(c.whiteCube, 0, 0, 1, 1, &white, face);
    readable(c.white);
    readable(c.whiteCube);
    begin(nullptr, true, true, true);
    return 1;
}
FAIL(0)
int vk_aa(int enabled) try {
    if (bool(c.ms.image) == bool(enabled))
        return 1;
    endPass();
    auto samples = VK_SAMPLE_COUNT_1_BIT;
    auto counts = c.limits.framebufferColorSampleCounts & c.limits.framebufferDepthSampleCounts;
    if (enabled)
        for (auto s : {VK_SAMPLE_COUNT_4_BIT, VK_SAMPLE_COUNT_2_BIT})
            if (counts & s) {
                samples = s;
                break;
            }
    if (enabled && samples == VK_SAMPLE_COUNT_1_BIT)
        throw std::runtime_error("GPU multisampling unavailable");
    discard(c.ms);
    discard(c.z);
    c.samples = samples;
    if (enabled)
        c.ms = makeTexture(c.back.w, c.back.h, 1, Multisample, samples);
    c.z = makeTexture(c.back.w, c.back.h, 1, Depth, samples);
    c.msNeedsRestore = enabled;
    begin(nullptr, true, false, true);
    return 1;
}
FAIL(0)
int vk_present(int vsync) try {
    cur();
    endPass();
    if (c.vsync != bool(vsync)) {
        c.vsync = vsync;
        c.swapDirty = true;
    }
    int drawableWidth = 0, drawableHeight = 0;
    if (!SDL_GetWindowSizeInPixels(c.win, &drawableWidth, &drawableHeight))
        throw std::runtime_error(SDL_GetError());
    const bool windowMinimized = (SDL_GetWindowFlags(c.win) & SDL_WINDOW_MINIMIZED) != 0 ||
                                 drawableWidth <= 0 || drawableHeight <= 0;
    if (windowMinimized || drawableWidth != c.drawableWidth || drawableHeight != c.drawableHeight)
        c.swapDirty = true;
    if (!windowMinimized && c.swapDirty) {
        createSwapchain();
        c.drawableWidth = drawableWidth;
        c.drawableHeight = drawableHeight;
    }
    auto &f = c.frames[c.frame];
    U index = 0;
    bool acquired = false, waitAcquire = false;
    Uint64 before = now();
    auto acquireResult = [&](VkResult r) {
        if (r == VK_SUBOPTIMAL_KHR || r == VK_ERROR_OUT_OF_DATE_KHR)
            c.swapDirty = true;
        else if (r != VK_SUCCESS && r != VK_NOT_READY && r != VK_TIMEOUT)
            vkCheck(r, "vkAcquireNextImageKHR");
        return r == VK_SUCCESS || r == VK_SUBOPTIMAL_KHR;
    };
    if (!c.swapchain || c.minimized || windowMinimized)
        c.swapDirty = true;
    else if (c.vsync) {
        acquired = waitAcquire = acquireResult(
            vkAcquireNextImageKHR(c.dev, c.swapchain, UINT64_MAX, f.acquired, VK_NULL_HANDLE, &index));
    } else {
        // Flip 0 must not wait for the display, like a Direct3D 11 blit-model Present(0). Windowed Windows
        // hands out an image whose semaphore signals only when the compositor lets go of it, and a submission
        // waiting on it would stall every later frame on the queue. Hold the image instead, and show the first
        // frame finished after its fence reports it free; until then frames are rendered but not shown.
        if (!c.held) {
            VK(vkResetFences(c.dev, 1, &c.acquireFence));
            c.held = acquireResult(
                vkAcquireNextImageKHR(c.dev, c.swapchain, 0, VK_NULL_HANDLE, c.acquireFence, &c.heldIndex));
        }
        if (c.held) {
            auto status = vkGetFenceStatus(c.dev, c.acquireFence);
            vkCheck(status, "vkGetFenceStatus");
            if (status == VK_SUCCESS) {
                acquired = true;
                index = c.heldIndex;
                c.held = false;
            }
        }
    }
    Uint64 after = now();
    if (trace.on) {
        trace.acquireTicks += after - before;
        if (trace.last)
            trace.frameTicks += after - trace.last;
        trace.last = after;
    }
    if (acquired) {
        blitToSwapchain(index);
        trace.shown++;
    }
    endFrame(waitAcquire ? f.acquired : VK_NULL_HANDLE, acquired ? c.rendered[index] : VK_NULL_HANDLE);
    if (acquired) {
        VkPresentInfoKHR pi{VK_STRUCTURE_TYPE_PRESENT_INFO_KHR};
        pi.waitSemaphoreCount = 1;
        pi.pWaitSemaphores = &c.rendered[index];
        pi.swapchainCount = 1;
        pi.pSwapchains = &c.swapchain;
        pi.pImageIndices = &index;
        auto r = vkQueuePresentKHR(c.queue, &pi);
        if (r == VK_ERROR_OUT_OF_DATE_KHR || r == VK_SUBOPTIMAL_KHR)
            c.swapDirty = true;
        else
            vkCheck(r, "vkQueuePresentKHR");
    }
    c.presents++;
    trace.report();
    return 1;
}
FAIL(0)
void vk_view(float x, float y, float w, float h) {
    c.view[0] = x;
    c.view[1] = y;
    c.view[2] = w;
    c.view[3] = h;
    if (c.inPass && c.scene)
        setViewport(x, y, w, h);
}
int vk_clear_viewport(float r, float g, float b, int clearColor, int clearDepth) try {
    Tex *t = c.sceneTarget ? c.sceneTarget : &c.back;
    const bool hasDepth = !c.sceneTarget || t->depth;
    clearDepth = clearDepth && hasDepth;
    if (!clearColor && !clearDepth)
        return 1;
    const float *v = c.view;
    if (v[0] == 0 && v[1] == 0 && v[2] == t->w && v[3] == t->h) {
        begin(t, true, clearColor, clearDepth, {{r, g, b, 1}});
        return 1;
    }
    // Load both attachments, then use the viewport to bound writes to either one.
    readable(c.white);
    begin(t, true);
    const bool multisampled = !c.sceneTarget && c.ms.image;
    bindPipeline(pipeline(false, 0, multisampled, clearDepth ? 0 : 2, true, false, hasDepth, true, clearColor));
    const float rect[] = {0, 0, 1, 1, 0, 0, 1, 1, r, g, b, 1, 0, 0, 1, 1};
    struct {
        float rect[16];
        U image;
    } pc;
    memcpy(pc.rect, rect, sizeof rect);
    pc.image = U(c.white.slot);
    auto cb = c.frames[c.frame].cmd;
    vkCmdPushConstants(cb, c.layout, VK_SHADER_STAGE_VERTEX_BIT | VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof pc, &pc);
    vkCmdDraw(cb, 4, 1, 0, 0);
    return 1;
}
FAIL(0)
int vk_clear(Tex *t, float r, float g, float b, float a, int clearColor, int clearDepth) try {
    begin(t, !t || t == c.sceneTarget, clearColor, clearDepth, {{r, g, b, a}});
    return 1;
}
FAIL(0)
Tex *vk_texture(U w, U h, U levels, const void *data) try {
    auto t = new Tex(makeTexture(w, h, levels, Color));
    try {
        if (data)
            upload(*t, 0, 0, w, h, data);
        else
            begin(t, false, true);
    } catch (...) {
        discard(*t);
        delete t;
        throw;
    }
    return t;
}
FAIL(nullptr)
Tex *vk_cube(U w, U h) try { return new Tex(makeTexture(w, h, 1, Cube)); }
FAIL(nullptr)
// Face index in Vulkan layer order (+X, -X, +Y, -Y, +Z, -Z); the face stays owned by the caller.
void vk_cube_face(Tex *cube, int face, Tex *texture) {
    cube->faces[face] = texture;
    texture->changed = true;
}
int vk_texture_depth(Tex *t) try {
    if (!t->depth)
        t->depth = new Tex(makeTexture(t->w, t->h, 1, Depth));
    return 1;
}
FAIL(0)
void vk_scene_target(Tex *t) {
    endPass();
    c.sceneTarget = t;
}
void vk_free_texture(Tex *t) {
    if (c.target == t) {
        endPass();
        c.target = nullptr;
    }
    try {
        discard(*t);
    } catch (const std::exception &ex) {
        SDL_SetError("%s", ex.what());
    }
    delete t;
}
int vk_upload(Tex *t, U x, U y, U w, U h, const void *data) try {
    upload(t ? *t : c.back, x, y, w, h, data);
    return 1;
}
FAIL(0)
int vk_read(Tex *t, U x, U y, U w, U h, void *data) try {
    Tex &s = t ? *t : c.back;
    U n = w * h * 4;
    auto buffer = makeBuffer(n, VK_BUFFER_USAGE_TRANSFER_DST_BIT,
                             VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
                             VK_MEMORY_PROPERTY_HOST_CACHED_BIT);
    try {
        transition(s, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL);
        auto cb = cmd();
        endPass();
        VkBufferImageCopy r{};
        r.imageSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
        r.imageOffset = {int(x), int(y), 0};
        r.imageExtent = {w, h, 1};
        vkCmdCopyImageToBuffer(cb, s.image, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, buffer.buffer, 1, &r);
        auto &f = c.frames[c.frame];
        flush();
        VK(vkWaitForFences(c.dev, 1, &f.fence, VK_TRUE, UINT64_MAX));
        f.pending = false;
        memcpy(data, buffer.data(), n);
    } catch (...) {
        vkDeviceWaitIdle(c.dev);
        destroyNow(buffer);
        throw;
    }
    destroyNow(buffer);
    return 1;
}
FAIL(0)
int vk_copy(Tex *s, Tex *d, U sx, U sy, U dx, U dy, U w, U h) try {
    Tex &src = s ? *s : c.back, &dst = d ? *d : c.back;
    if (&src == &dst) {
        Tex scratch = makeTexture(w, h, 1, Color);
        copyImage(src, sx, sy, scratch, 0, 0, w, h);
        copyImage(scratch, 0, 0, dst, dx, dy, w, h);
        discard(scratch);
    } else
        copyImage(src, sx, sy, dst, dx, dy, w, h);
    dst.dirty = dst.levels > 1;
    dst.changed = true;
    if (&dst == &c.back && c.ms.image)
        c.msNeedsRestore = true;
    return 1;
}
FAIL(0)
Mesh *vk_mesh(U v, U i) try {
    if (!v || !i)
        throw std::runtime_error("empty mesh");
    auto m = new Mesh{v, i};
    m->dev = c.dev;
    try {
        m->v = allocate(c.vertices, v);
        m->i = allocate(c.indices, i);
    } catch (...) {
        if (m->v.length)
            deallocate(c.vertices, m->v);
        delete m;
        throw;
    }
    return m;
}
FAIL(nullptr)
void vk_free_mesh(Mesh *m) {
    // A mesh outliving its device has nothing left to release. Pooled space is reused safely: copies into
    // the shared buffers wait for earlier draws.
    if (m->dev == c.dev && c.dev && !m->streaming) {
        deallocate(c.vertices, m->v);
        deallocate(c.indices, m->i);
    }
    delete m;
}
int vk_update(Mesh *m, const void *v, U nv, const void *i, U ni) try {
    if (nv > m->vertices || ni > m->indices)
        throw std::runtime_error("mesh capacity exceeded");
    if (m->lastUpdate != c.presents) {
        m->streak = m->lastUpdate + 2 >= c.presents ? m->streak + 1 : 0;
        m->lastUpdate = c.presents;
    }
    // Streaming starts on an update that supplies both vertices and indices, so the copy here is complete.
    if (!m->streaming && m->streak >= 3 && nv && ni) {
        m->streaming = true;
        m->shadow.resize(Size(m->vertices) * vertexSize + Size(m->indices) * 4);
        deallocate(c.vertices, m->v);
        deallocate(c.indices, m->i);
    }
    if (m->streaming) {
        if (nv && !v)
            throw std::runtime_error("null vertex pointer in vk_update");
        if (ni && !i)
            throw std::runtime_error("null index pointer in vk_update");
        if (nv)
            memcpy(m->shadow.data(), v, Size(nv) * vertexSize);
        if (ni)
            memcpy(m->shadow.data() + Size(m->vertices) * vertexSize, i, Size(ni) * 4);
        m->usedVertices = std::max(m->usedVertices, nv);
        m->usedIndices = std::max(m->usedIndices, ni);
        m->streamSerial = 0;
        return 1;
    }
    endPass();
    if (nv || ni) {
        if (c.buffersRead || c.buffersWritten) {
            // Earlier draws or copies must finish before the shared pools are written again.
            memoryBarrier();
            c.buffersRead = false;
            c.buffersWritten = false;
        }
        if (nv)
            putPooled(c.vertices, m->v, v, nv);
        if (ni)
            putPooled(c.indices, m->i, i, ni);
        uploaded(Size(nv) * vertexSize + Size(ni) * 4);
    }
    return 1;
}
FAIL(0)
int vk_draw(Mesh *m, U count, Tex **textures, int *filters, const float *vs, const float *fs, int blend,
            int depthMode, int twoSided, int wire, int flipped) try {
    Uint64 drawStart = trace.on ? now() : 0;
    // Each stage names a 2D image and a cube map; the shader samples the one its texgen mode needs.
    MeshPushConstants pc{};
    // The material starts with the fog vector followed by (fog end, mask, effects, LOD bias).
    pc.vertexFlags = (U(fs[6]) & 0x10000) != 0 ? 1u : 0u;
    for (U s = 0; s < 8; s++) {
        Tex *t = textures[s];
        const float *stage = fs + 8 + s * 12;
        if (!t || stage[7] == 0)
            continue;
        pc.stageCount = s + 1;
        if (stage[3] >= 2)
            pc.vertexFlags |= 2u;
        U image = U(c.white.slot), cube = U(c.whiteCube.slot);
        if (t->cube()) {
            syncCube(*t);
            cube = U(t->slot);
        } else {
            mip(*t);
            image = U(t->slot);
        }
        readable(*t);
        pc.textures[s] = image | cube << 16;
        pc.samplers |= U(filters[s] & 3) << (2 * s);
    }
    begin(c.sceneTarget, true);
    auto &f = c.frames[c.frame];
    const bool multisampled = !c.sceneTarget && c.ms.image;
    bindPipeline(pipeline(true, blend, multisampled, depthMode, twoSided, wire, c.passDepth, false, true,
                          flipped != 0));
    U firstIndex = 0;
    int vertexOffset = 0;
    if (m->streaming) {
        if (m->streamSerial != f.serial) {
            Size vBytes = Size(m->usedVertices) * vertexSize, iBytes = Size(m->usedIndices) * 4;
            auto s = stage(vBytes + iBytes);
            memcpy(s.data, m->shadow.data(), vBytes);
            memcpy(s.data + vBytes, m->shadow.data() + Size(m->vertices) * vertexSize, iBytes);
            m->streamBuffer = s.buffer;
            m->streamOffset = s.offset;
            m->streamSerial = f.serial;
        }
        bindVertices(m->streamBuffer, m->streamOffset, m->streamBuffer,
                     m->streamOffset + Size(m->usedVertices) * vertexSize);
    } else {
        bindVertices(c.vertices.chunks[m->v.chunk].buffer.buffer, 0, c.indices.chunks[m->i.chunk].buffer.buffer, 0);
        firstIndex = m->i.offset;
        vertexOffset = int(m->v.offset);
    }
    if (f.draws == f.capacity) {
        flushMeshBatch();
        growRecords(f);
        bindRecords(f);
    }
    memcpy(f.scenes.data() + Size(f.draws) * sceneSize, vs, sceneSize);
    memcpy(f.materials.data() + Size(f.draws) * materialSize, fs, (2 + 3 * pc.stageCount) * 16);
    pc.record = f.draws++;
    // Batch adjacent opaque draws with identical geometry and bindings. Each instance still reads its own
    // transforms and material. The render pass, pipeline, viewport and buffer lifetime delimit the batch.
    bool canBatch = !m->streaming && blend == 0 && depthMode == 0 && !wire;
    auto &batch = c.batch;
    if (canBatch && batch.instanceCount && batch.indexCount == count && batch.firstIndex == firstIndex &&
        batch.vertexOffset == vertexOffset && batch.constants.samplers == pc.samplers &&
        batch.constants.stageCount == pc.stageCount && batch.constants.vertexFlags == pc.vertexFlags &&
        !memcmp(batch.constants.textures, pc.textures, sizeof pc.textures)) {
        batch.instanceCount++;
    } else {
        flushMeshBatch();
        batch = {pc, count, 1, firstIndex, vertexOffset};
        if (!canBatch)
            flushMeshBatch();
    }
    trace.draws++;
    if (trace.on)
        trace.drawTicks += now() - drawStart;
    return 1;
}
FAIL(0)
int vk_blit(Tex *s, Tex *d, int blend, const float *rects, int n) try {
    mip(*s);
    readable(*s);
    begin(d, false);
    drawBlit(*s, blend, rects, n, !d && c.ms.image);
    return 1;
}
FAIL(0)
void vk_end_scene() { endPass(); }

// SDL3_ttf ABI. Render one Latin-1/CP1252 glyph into its atlas cell.
bool TTF_Init();
void TTF_Quit();
void *TTF_OpenFont(const char *, float);
void TTF_CloseFont(void *);
int TTF_GetFontHeight(void *);
void TTF_SetFontStyle(void *, int);
SDL_Surface *TTF_RenderGlyph_Blended(void *, Uint32, SDL_Color);
int vk_font(const char *file, int height, int style, const Uint32 *codepoints, int *widths,
            unsigned char *pixels, int cell) {
    if (!TTF_Init())
        return 0;
    auto font = TTF_OpenFont(file, float(height) * 0.84f);
    if (!font) {
        TTF_Quit();
        return 0;
    }
    TTF_SetFontStyle(font, style);
    int line = std::min(cell, TTF_GetFontHeight(font));
    for (int i = 32; i < 256; i++) {
        auto raw = TTF_RenderGlyph_Blended(font, codepoints[i], {255, 255, 255, 255});
        if (!raw)
            continue;
        auto image = SDL_ConvertSurface(raw, SDL_PIXELFORMAT_RGBA32);
        SDL_DestroySurface(raw);
        if (!image)
            continue;
        widths[i] = std::min(cell, image->w);
        for (int y = 0; y < std::min(line, image->h); y++) {
            auto dest = pixels + 4 * ((i / 16 * cell + y) * 16 * cell + i % 16 * cell);
            memcpy(dest, static_cast<unsigned char *>(image->pixels) + y * image->pitch, widths[i] * 4);
        }
        SDL_DestroySurface(image);
    }
    TTF_CloseFont(font);
    TTF_Quit();
    return line;
}
}
