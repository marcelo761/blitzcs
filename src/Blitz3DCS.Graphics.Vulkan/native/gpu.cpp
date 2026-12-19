// SDL owns Vulkan synchronization, resource cycling, and the swapchain.
// A Blitz display is single-threaded. Passes stay open across consecutive draws.
#include "shaders.h"
#include <SDL3/SDL.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <stdexcept>

namespace {
using U = Uint32;
constexpr auto rgba = SDL_GPU_TEXTUREFORMAT_R8G8B8A8_UNORM;
constexpr auto depth = SDL_GPU_TEXTUREFORMAT_D32_FLOAT;
struct Tex {
    SDL_GPUTexture *gpu;
    U w, h, levels;
    bool dirty = false;
    SDL_GPUTexture *depthAttachment{};
    // A cube map samples six ordinary face textures; faces copy into it when they changed since the last draw.
    bool cube = false, changed = true;
    Tex *faces[6]{};
};
struct Mesh {
    SDL_GPUBuffer *v, *i;
    U vertices, indices;
};
struct Context {
    SDL_GPUDevice *dev{};
    SDL_Window *win{};
    SDL_GPUCommandBuffer *cmd{};
    SDL_GPURenderPass *pass{};
    Tex back{}, white{}, whiteCube{}, ms{}, z{};
    SDL_GPUShader *shaders[4]{};
    SDL_GPUSampler *samplers[4]{};
    SDL_GPUGraphicsPipeline *pipes[4096]{};
    Tex *target{}, *sceneTarget{};
    bool scene{}, msNeedsRestore{}, vsync = true, claimed{};
    SDL_GPUSampleCount samples{};
    SDL_GPUViewport viewport{};
    size_t bytes{};
} c;
template <typename T> T check(T v) {
    if (!v)
        throw std::runtime_error(SDL_GetError());
    return v;
}
#define FAIL(ret)                                                                                          \
    catch (const std::exception &ex) {                                                                     \
        SDL_SetError("%s", ex.what());                                                                     \
        return ret;                                                                                        \
    }
void endPass() {
    if (c.pass) {
        SDL_EndGPURenderPass(c.pass);
        c.pass = nullptr;
    }
}
SDL_GPUCommandBuffer *cmd() {
    if (!c.cmd)
        c.cmd = check(SDL_AcquireGPUCommandBuffer(c.dev));
    return c.cmd;
}
void submit() {
    endPass();
    if (c.cmd) {
        auto p = c.cmd;
        c.cmd = nullptr;
        check(SDL_SubmitGPUCommandBuffer(p));
        c.bytes = 0;
    }
}
Tex texture(U w, U h, U levels = 1, bool isDepth = false,
            SDL_GPUSampleCount samples = SDL_GPU_SAMPLECOUNT_1, bool cube = false) {
    SDL_GPUTextureCreateInfo info{};
    info.type = cube ? SDL_GPU_TEXTURETYPE_CUBE : SDL_GPU_TEXTURETYPE_2D;
    info.format = isDepth ? depth : rgba;
    info.width = w;
    info.height = h;
    info.layer_count_or_depth = cube ? 6 : 1;
    info.num_levels = levels;
    info.sample_count = samples;
    info.usage = isDepth ? SDL_GPU_TEXTUREUSAGE_DEPTH_STENCIL_TARGET
                 : cube  ? SDL_GPU_TEXTUREUSAGE_SAMPLER
                         : SDL_GPU_TEXTUREUSAGE_COLOR_TARGET;
    if (!isDepth && !cube && samples == SDL_GPU_SAMPLECOUNT_1)
        info.usage |= SDL_GPU_TEXTUREUSAGE_SAMPLER;
    Tex t{check(SDL_CreateGPUTexture(c.dev, &info)), w, h, levels};
    t.cube = cube;
    return t;
}
void release(Tex &t) {
    if (t.gpu)
        SDL_ReleaseGPUTexture(c.dev, t.gpu);
    if (t.depthAttachment)
        SDL_ReleaseGPUTexture(c.dev, t.depthAttachment);
    t = {};
}
void restoreMultisampleColor();
void begin(Tex *t, bool scene, bool clear = false, bool clearZ = false, SDL_FColor color = {}) {
    if (!t)
        t = &c.back;
    if (c.pass && c.target == t && c.scene == scene && !clear && !clearZ)
        return;
    endPass();
    c.target = t;
    c.scene = scene;
    SDL_GPUColorTargetInfo col{};
    col.texture = t->gpu;
    col.load_op = clear ? SDL_GPU_LOADOP_CLEAR : SDL_GPU_LOADOP_LOAD;
    col.store_op = SDL_GPU_STOREOP_STORE;
    col.clear_color = color;
    // 2D and 3D must share color even when a later camera only draws a small viewport.
    // Resolving a stale multisample target would replace the entire 2D backbuffer.
    if (t == &c.back && c.ms.gpu) {
        if (!clear && c.msNeedsRestore)
            restoreMultisampleColor();
        c.msNeedsRestore = false;
        col.texture = c.ms.gpu;
        col.resolve_texture = t->gpu;
        col.store_op = SDL_GPU_STOREOP_RESOLVE_AND_STORE;
    }
    SDL_GPUDepthStencilTargetInfo z{};
    z.texture = t == &c.back ? c.z.gpu : t->depthAttachment;
    z.clear_depth = 1;
    z.load_op = clearZ ? SDL_GPU_LOADOP_CLEAR : SDL_GPU_LOADOP_LOAD;
    z.store_op = SDL_GPU_STOREOP_STORE;
    z.stencil_load_op = SDL_GPU_LOADOP_DONT_CARE;
    z.stencil_store_op = SDL_GPU_STOREOP_DONT_CARE;
    c.pass = check(SDL_BeginGPURenderPass(cmd(), &col, 1, (scene || clearZ) && z.texture ? &z : nullptr));
    if (scene)
        SDL_SetGPUViewport(c.pass, &c.viewport);
    t->dirty = t->levels > 1;
    t->changed = true;
}
void mip(Tex *t) {
    if (t->dirty) {
        endPass();
        SDL_GenerateMipmapsForGPUTexture(cmd(), t->gpu);
        t->dirty = false;
    }
}
SDL_GPUTransferBuffer *transfer(U n, const void *data) {
    SDL_GPUTransferBufferCreateInfo ti{};
    ti.size = n;
    ti.usage = data ? SDL_GPU_TRANSFERBUFFERUSAGE_UPLOAD : SDL_GPU_TRANSFERBUFFERUSAGE_DOWNLOAD;
    auto b = check(SDL_CreateGPUTransferBuffer(c.dev, &ti));
    if (data) {
        auto dst = check(SDL_MapGPUTransferBuffer(c.dev, b, false));
        memcpy(dst, data, n);
        SDL_UnmapGPUTransferBuffer(c.dev, b);
    }
    return b;
}
void upload(Tex *t, U x, U y, U w, U h, const void *data, U layer = 0) {
    endPass();
    U n = w * h * 4;
    auto buf = transfer(n, data);
    SDL_GPUTextureTransferInfo src{buf, 0, w, h};
    SDL_GPUTextureRegion dst{t->gpu, 0, layer, x, y, 0, w, h, 1};
    auto p = check(SDL_BeginGPUCopyPass(cmd()));
    SDL_UploadToGPUTexture(p, &src, &dst, false);
    SDL_EndGPUCopyPass(p);
    SDL_ReleaseGPUTransferBuffer(c.dev, buf);
    t->dirty = t->levels > 1;
    t->changed = true;
    if (t == &c.back && c.ms.gpu)
        c.msNeedsRestore = true;
    if ((c.bytes += n) > 64 * 1024 * 1024)
        submit();
}
void putBuffer(SDL_GPUBuffer *dest, const void *data, U n) {
    auto buf = transfer(n, data);
    SDL_GPUTransferBufferLocation from{buf, 0};
    SDL_GPUBufferRegion to{dest, 0, n};
    auto pass = check(SDL_BeginGPUCopyPass(cmd()));
    SDL_UploadToGPUBuffer(pass, &from, &to, true);
    SDL_EndGPUCopyPass(pass);
    SDL_ReleaseGPUTransferBuffer(c.dev, buf);
    if ((c.bytes += n) > 64 * 1024 * 1024)
        submit();
}
template <size_t N> SDL_GPUShader *shader(const unsigned char (&data)[N], bool frag, U count) {
    SDL_GPUShaderCreateInfo info{};
    info.code = data;
    info.code_size = N;
    info.entrypoint = "main";
    info.format = SDL_GPU_SHADERFORMAT_SPIRV;
    info.stage = frag ? SDL_GPU_SHADERSTAGE_FRAGMENT : SDL_GPU_SHADERSTAGE_VERTEX;
    info.num_samplers = count;
    info.num_uniform_buffers = frag && count == 1 ? 0 : 1;
    return check(SDL_CreateGPUShader(c.dev, &info));
}
SDL_GPUGraphicsPipeline *pipeline(bool mesh, int blend, bool multisampled, int depthMode = 2,
                                  bool twoSided = true, bool wire = false, bool hasDepth = true,
                                  bool viewportClear = false, bool writeColor = true, bool flipped = false) {
    int key = blend | (depthMode << 2) | (mesh << 4) | (twoSided << 5) | (wire << 6) |
              (multisampled << 7) | (!hasDepth << 8) | (viewportClear << 9) | (!writeColor << 10) |
              (flipped << 11);
    if (c.pipes[key])
        return c.pipes[key];
    SDL_GPUGraphicsPipelineCreateInfo p{};
    p.vertex_shader = c.shaders[mesh ? 0 : 2];
    p.fragment_shader = c.shaders[mesh ? 1 : 3];
    p.primitive_type = mesh ? SDL_GPU_PRIMITIVETYPE_TRIANGLELIST : SDL_GPU_PRIMITIVETYPE_TRIANGLESTRIP;
    SDL_GPUColorTargetDescription color{};
    color.format = rgba;
    auto &b = color.blend_state;
    b.enable_blend = blend != 0;
    b.enable_color_write_mask = !writeColor;
    b.src_color_blendfactor = blend == 2 ? SDL_GPU_BLENDFACTOR_DST_COLOR : SDL_GPU_BLENDFACTOR_SRC_ALPHA;
    b.dst_color_blendfactor = blend == 2   ? SDL_GPU_BLENDFACTOR_ZERO
                              : blend == 3 ? SDL_GPU_BLENDFACTOR_ONE
                                           : SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA;
    b.src_alpha_blendfactor = SDL_GPU_BLENDFACTOR_ONE;
    b.dst_alpha_blendfactor = SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA;
    b.color_blend_op = b.alpha_blend_op = SDL_GPU_BLENDOP_ADD;
    p.target_info.num_color_targets = 1;
    p.target_info.color_target_descriptions = &color;
    SDL_GPUVertexBufferDescription vb{0, 56, SDL_GPU_VERTEXINPUTRATE_VERTEX, 0};
    SDL_GPUVertexAttribute a[] = {{0, 0, SDL_GPU_VERTEXELEMENTFORMAT_FLOAT3, 0},
                                  {1, 0, SDL_GPU_VERTEXELEMENTFORMAT_FLOAT4, 12},
                                  {2, 0, SDL_GPU_VERTEXELEMENTFORMAT_FLOAT3, 28},
                                  {3, 0, SDL_GPU_VERTEXELEMENTFORMAT_FLOAT2, 40},
                                  {4, 0, SDL_GPU_VERTEXELEMENTFORMAT_FLOAT2, 48}};
    if (mesh || viewportClear) {
        p.target_info.has_depth_stencil_target = hasDepth;
        if (hasDepth)
            p.target_info.depth_stencil_format = depth;
        p.depth_stencil_state.enable_depth_test = hasDepth && depthMode != 2;
        p.depth_stencil_state.enable_depth_write = hasDepth && depthMode == 0;
        p.depth_stencil_state.compare_op = viewportClear ? SDL_GPU_COMPAREOP_ALWAYS : SDL_GPU_COMPAREOP_LESS_OR_EQUAL;
    }
    if (mesh) {
        p.vertex_input_state = {&vb, 1, a, 5};
        // Mirror passes reflect the view, which reverses the winding of every triangle.
        p.rasterizer_state.front_face = flipped ? SDL_GPU_FRONTFACE_COUNTER_CLOCKWISE : SDL_GPU_FRONTFACE_CLOCKWISE;
        p.rasterizer_state.cull_mode = twoSided ? SDL_GPU_CULLMODE_NONE : SDL_GPU_CULLMODE_BACK;
        p.rasterizer_state.fill_mode = wire ? SDL_GPU_FILLMODE_LINE : SDL_GPU_FILLMODE_FILL;
    }
    p.multisample_state.sample_count = multisampled ? c.samples : SDL_GPU_SAMPLECOUNT_1;
    p.rasterizer_state.enable_depth_clip = true;
    return c.pipes[key] = check(SDL_CreateGPUGraphicsPipeline(c.dev, &p));
}
void drawBlit(Tex *s, int blend, const float *rects, int n, bool multisampled) {
    SDL_BindGPUGraphicsPipeline(c.pass, pipeline(false, blend, multisampled));
    SDL_GPUTextureSamplerBinding bind{s->gpu, c.samplers[3]};
    SDL_BindGPUFragmentSamplers(c.pass, 0, &bind, 1);
    for (int i = 0; i < n; i++) {
        SDL_PushGPUVertexUniformData(cmd(), 0, rects + i * 16, 64);
        SDL_DrawGPUPrimitives(c.pass, 4, 1, 0, 0);
    }
}
void syncCube(Tex *cube) {
    for (U face = 0; face < 6; face++) {
        auto f = cube->faces[face];
        if (!f || !f->changed)
            continue;
        endPass();
        SDL_GPUTextureLocation src{f->gpu, 0, 0, 0, 0, 0}, dst{cube->gpu, 0, face, 0, 0, 0};
        auto p = check(SDL_BeginGPUCopyPass(cmd()));
        SDL_CopyGPUTextureToTexture(p, &src, &dst, cube->w, cube->h, 1, false);
        SDL_EndGPUCopyPass(p);
        f->changed = false;
    }
}
// CopyRect and pixel uploads write directly to the single-sample backbuffer.
// Expand it once before the next load, without resolving into the texture we sample.
void restoreMultisampleColor() {
    SDL_GPUColorTargetInfo col{};
    col.texture = c.ms.gpu;
    col.load_op = SDL_GPU_LOADOP_DONT_CARE;
    col.store_op = SDL_GPU_STOREOP_STORE;
    c.pass = check(SDL_BeginGPURenderPass(cmd(), &col, 1, nullptr));
    constexpr float full[] = {0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 1, 1, 0, 0, 1, 1};
    drawBlit(&c.back, 0, full, 1, true);
    endPass();
}
} // namespace
extern "C" {
const char *vk_error() { return SDL_GetError(); }
void vk_close() {
    if (!c.dev)
        return;
    endPass();
    if (c.cmd)
        SDL_SubmitGPUCommandBuffer(c.cmd);
    SDL_WaitForGPUIdle(c.dev);
    for (auto p : c.pipes)
        if (p)
            SDL_ReleaseGPUGraphicsPipeline(c.dev, p);
    for (auto s : c.samplers)
        if (s)
            SDL_ReleaseGPUSampler(c.dev, s);
    for (auto s : c.shaders)
        if (s)
            SDL_ReleaseGPUShader(c.dev, s);
    release(c.back);
    release(c.z);
    release(c.ms);
    release(c.white);
    release(c.whiteCube);
    if (c.claimed)
        SDL_ReleaseWindowFromGPUDevice(c.dev, c.win);
    SDL_DestroyGPUDevice(c.dev);
    c = {};
}
int vk_open(SDL_Window *window, U w, U h) try {
    c.dev = check(SDL_CreateGPUDevice(SDL_GPU_SHADERFORMAT_SPIRV, SDL_getenv("BLITZCS_VK_DEBUG") != nullptr,
                                      "vulkan"));
    c.win = window;
    c.claimed = check(SDL_ClaimWindowForGPUDevice(c.dev, window));
    fprintf(stderr, "Blitz3DCS: %s / %s / %ux%u\n", SDL_GetGPUDeviceDriver(c.dev),
            SDL_GetStringProperty(SDL_GetGPUDeviceProperties(c.dev), SDL_PROP_GPU_DEVICE_NAME_STRING,
                                  "unknown"),
            w, h);
    c.viewport = {0, 0, float(w), float(h), 0, 1};
    c.shaders[0] = shader(mesh_vert, false, 0);
    c.shaders[1] = shader(mesh_frag, true, 16);
    c.shaders[2] = shader(blit_vert, false, 0);
    c.shaders[3] = shader(blit_frag, true, 1);
    for (int i = 0; i < 4; i++) {
        SDL_GPUSamplerCreateInfo info{};
        info.min_filter = info.mag_filter = SDL_GPU_FILTER_LINEAR;
        info.mipmap_mode = SDL_GPU_SAMPLERMIPMAPMODE_LINEAR;
        info.address_mode_u =
            (i & 1) ? SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE : SDL_GPU_SAMPLERADDRESSMODE_REPEAT;
        info.address_mode_v =
            (i & 2) ? SDL_GPU_SAMPLERADDRESSMODE_CLAMP_TO_EDGE : SDL_GPU_SAMPLERADDRESSMODE_REPEAT;
        info.max_lod = 32;
        c.samplers[i] = check(SDL_CreateGPUSampler(c.dev, &info));
    }
    c.back = texture(w, h);
    c.z = texture(w, h, 1, true);
    c.white = texture(1, 1);
    U white = 0xffffffff;
    upload(&c.white, 0, 0, 1, 1, &white);
    c.whiteCube = texture(1, 1, 1, false, SDL_GPU_SAMPLECOUNT_1, true);
    for (U face = 0; face < 6; face++)
        upload(&c.whiteCube, 0, 0, 1, 1, &white, face);
    begin(nullptr, true, true, true);
    return 1;
}
FAIL(0)
int vk_aa(int enabled) try {
    if (bool(c.ms.gpu) == bool(enabled))
        return 1;
    endPass();
    auto samples = SDL_GPU_SAMPLECOUNT_1;
    if (enabled)
        for (auto s : {SDL_GPU_SAMPLECOUNT_4, SDL_GPU_SAMPLECOUNT_2})
            if (SDL_GPUTextureSupportsSampleCount(c.dev, rgba, s) &&
                SDL_GPUTextureSupportsSampleCount(c.dev, depth, s)) {
                samples = s;
                break;
            }
    if (enabled && !samples)
        throw std::runtime_error("GPU multisampling unavailable");
    release(c.ms);
    release(c.z);
    c.samples = samples;
    if (enabled)
        c.ms = texture(c.back.w, c.back.h, 1, false, samples);
    c.z = texture(c.back.w, c.back.h, 1, true, samples);
    c.msNeedsRestore = enabled;
    begin(nullptr, true, false, true);
    return 1;
}
FAIL(0)
int vk_present(int vsync) try {
    endPass();
    if (c.vsync != bool(vsync)) {
        auto mode = vsync ? SDL_GPU_PRESENTMODE_VSYNC : SDL_GPU_PRESENTMODE_MAILBOX;
        if (!SDL_WindowSupportsGPUPresentMode(c.dev, c.win, mode))
            mode = SDL_GPU_PRESENTMODE_IMMEDIATE;
        if (SDL_WindowSupportsGPUPresentMode(c.dev, c.win, mode))
            check(SDL_SetGPUSwapchainParameters(c.dev, c.win, SDL_GPU_SWAPCHAINCOMPOSITION_SDR, mode));
        c.vsync = vsync;
    }
    SDL_GPUTexture *screen = nullptr;
    U w, h;
    check(SDL_WaitAndAcquireGPUSwapchainTexture(cmd(), c.win, &screen, &w, &h));
    if (screen) {
        SDL_GPUBlitInfo b{};
        b.source = {c.back.gpu, 0, 0, 0, 0, c.back.w, c.back.h};
        b.destination = {screen, 0, 0, 0, 0, w, h};
        b.load_op = SDL_GPU_LOADOP_DONT_CARE;
        b.filter = SDL_GPU_FILTER_LINEAR;
        SDL_BlitGPUTexture(cmd(), &b);
    }
    submit();
    return 1;
}
FAIL(0)
void vk_view(float x, float y, float w, float h) {
    c.viewport = {x, y, w, h, 0, 1};
    if (c.pass && c.scene)
        SDL_SetGPUViewport(c.pass, &c.viewport);
}
int vk_clear_viewport(float r, float g, float b, int clearColor, int clearDepth) try {
    Tex *t = c.sceneTarget ? c.sceneTarget : &c.back;
    const bool hasDepth = !c.sceneTarget || t->depthAttachment;
    clearDepth = clearDepth && hasDepth;
    if (!clearColor && !clearDepth)
        return 1;
    const auto &v = c.viewport;
    if (v.x == 0 && v.y == 0 && v.w == t->w && v.h == t->h) {
        begin(t, true, clearColor, clearDepth, {r, g, b, 1});
        return 1;
    }

    // Load both attachments, then use the viewport to bound writes to either one.
    begin(t, true);
    const bool multisampled = !c.sceneTarget && c.ms.gpu;
    SDL_BindGPUGraphicsPipeline(c.pass, pipeline(false, 0, multisampled, clearDepth ? 0 : 2,
                                                true, false, hasDepth, true, clearColor));
    SDL_GPUTextureSamplerBinding white{c.white.gpu, c.samplers[3]};
    SDL_BindGPUFragmentSamplers(c.pass, 0, &white, 1);
    const float rect[] = {0, 0, 1, 1, 0, 0, 1, 1, r, g, b, 1, 0, 0, 1, 1};
    SDL_PushGPUVertexUniformData(cmd(), 0, rect, sizeof(rect));
    SDL_DrawGPUPrimitives(c.pass, 4, 1, 0, 0);
    return 1;
}
FAIL(0)
int vk_clear(Tex *t, float r, float g, float b, float a, int clearColor, int clearDepth) try {
    begin(t, !t || t == c.sceneTarget, clearColor, clearDepth, {r, g, b, a});
    return 1;
}
FAIL(0)
Tex *vk_texture(U w, U h, U levels, const void *data) try {
    auto t = new Tex(texture(w, h, levels));
    if (data)
        upload(t, 0, 0, w, h, data);
    else
        begin(t, false, true);
    return t;
}
FAIL(nullptr)
Tex *vk_cube(U w, U h) try { return new Tex(texture(w, h, 1, false, SDL_GPU_SAMPLECOUNT_1, true)); }
FAIL(nullptr)
// Face index in Vulkan layer order (+X, -X, +Y, -Y, +Z, -Z); the face stays owned by the caller.
void vk_cube_face(Tex *cube, int face, Tex *texture) {
    cube->faces[face] = texture;
    texture->changed = true;
}
int vk_texture_depth(Tex *t) try {
    if (!t->depthAttachment)
        t->depthAttachment = texture(t->w, t->h, 1, true).gpu;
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
    release(*t);
    delete t;
}
int vk_upload(Tex *t, U x, U y, U w, U h, const void *data) try {
    upload(t ? t : &c.back, x, y, w, h, data);
    return 1;
}
FAIL(0)
int vk_read(Tex *t, U x, U y, U w, U h, void *data) try {
    if (!t)
        t = &c.back;
    endPass();
    U n = w * h * 4;
    auto buf = transfer(n, nullptr);
    SDL_GPUTextureRegion src{t->gpu, 0, 0, x, y, 0, w, h, 1};
    SDL_GPUTextureTransferInfo dst{buf, 0, w, h};
    auto p = check(SDL_BeginGPUCopyPass(cmd()));
    SDL_DownloadFromGPUTexture(p, &src, &dst);
    SDL_EndGPUCopyPass(p);
    auto fence = check(SDL_SubmitGPUCommandBufferAndAcquireFence(c.cmd));
    c.cmd = nullptr;
    c.bytes = 0;
    check(SDL_WaitForGPUFences(c.dev, true, &fence, 1));
    SDL_ReleaseGPUFence(c.dev, fence);
    memcpy(data, check(SDL_MapGPUTransferBuffer(c.dev, buf, false)), n);
    SDL_UnmapGPUTransferBuffer(c.dev, buf);
    SDL_ReleaseGPUTransferBuffer(c.dev, buf);
    return 1;
}
FAIL(0)
int vk_copy(Tex *s, Tex *d, U sx, U sy, U dx, U dy, U w, U h) try {
    if (!s)
        s = &c.back;
    if (!d)
        d = &c.back;
    endPass();
    SDL_GPUTextureLocation src{s->gpu, 0, 0, sx, sy, 0}, dst{d->gpu, 0, 0, dx, dy, 0};
    Tex tmp{};
    if (s == d)
        tmp = texture(w, h);
    auto p = check(SDL_BeginGPUCopyPass(cmd()));
    if (s == d) {
        SDL_GPUTextureLocation scratch{tmp.gpu, 0, 0, 0, 0, 0};
        SDL_CopyGPUTextureToTexture(p, &src, &scratch, w, h, 1, false);
        src = scratch;
    }
    SDL_CopyGPUTextureToTexture(p, &src, &dst, w, h, 1, false);
    SDL_EndGPUCopyPass(p);
    release(tmp);
    d->dirty = d->levels > 1;
    d->changed = true;
    if (d == &c.back && c.ms.gpu)
        c.msNeedsRestore = true;
    return 1;
}
FAIL(0)
Mesh *vk_mesh(U v, U i) try {
    SDL_GPUBufferCreateInfo vi{SDL_GPU_BUFFERUSAGE_VERTEX, v * 56, 0},
        ii{SDL_GPU_BUFFERUSAGE_INDEX, i * 4, 0};
    return new Mesh{check(SDL_CreateGPUBuffer(c.dev, &vi)), check(SDL_CreateGPUBuffer(c.dev, &ii)), v, i};
}
FAIL(nullptr)
void vk_free_mesh(Mesh *m) {
    SDL_ReleaseGPUBuffer(c.dev, m->v);
    SDL_ReleaseGPUBuffer(c.dev, m->i);
    delete m;
}
int vk_update(Mesh *m, const void *v, U nv, const void *i, U ni) try {
    if (nv > m->vertices || ni > m->indices)
        throw std::runtime_error("mesh capacity exceeded");
    endPass();
    if (nv)
        putBuffer(m->v, v, nv * 56);
    if (ni)
        putBuffer(m->i, i, ni * 4);
    return 1;
}
FAIL(0)
int vk_draw(Mesh *m, U count, Tex **textures, int *filters, const float *vs, const float *fs, int blend,
            int depthMode, int twoSided, int wire, int flipped) try {
    // Bindings 0-7 are 2D stages and 8-15 the same stages as cube maps; each stage uses one of the pair.
    SDL_GPUTextureSamplerBinding samplers[16];
    for (int i = 0; i < 8; i++) {
        auto t = textures[i] ? textures[i] : &c.white;
        if (t->cube) {
            syncCube(t);
            samplers[i] = {c.white.gpu, c.samplers[filters[i]]};
            samplers[8 + i] = {t->gpu, c.samplers[filters[i]]};
        } else {
            mip(t);
            samplers[i] = {t->gpu, c.samplers[filters[i]]};
            samplers[8 + i] = {c.whiteCube.gpu, c.samplers[filters[i]]};
        }
    }
    begin(c.sceneTarget, true);
    const bool hasDepth = !c.sceneTarget || c.sceneTarget->depthAttachment;
    const bool multisampled = !c.sceneTarget && c.ms.gpu;
    SDL_BindGPUGraphicsPipeline(c.pass, pipeline(true, blend, multisampled, depthMode, twoSided, wire, hasDepth,
                                                false, true, flipped != 0));
    SDL_GPUBufferBinding vb{m->v, 0}, ib{m->i, 0};
    SDL_BindGPUVertexBuffers(c.pass, 0, &vb, 1);
    SDL_BindGPUIndexBuffer(c.pass, &ib, SDL_GPU_INDEXELEMENTSIZE_32BIT);
    SDL_BindGPUFragmentSamplers(c.pass, 0, samplers, 16);
    SDL_PushGPUVertexUniformData(cmd(), 0, vs, 53 * 16);
    SDL_PushGPUFragmentUniformData(cmd(), 0, fs, 26 * 16);
    SDL_DrawGPUIndexedPrimitives(c.pass, count, 1, 0, 0, 0);
    return 1;
}
FAIL(0)
int vk_blit(Tex *s, Tex *d, int blend, const float *rects, int n) try {
    mip(s);
    begin(d, false);
    drawBlit(s, blend, rects, n, !d && c.ms.gpu);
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
