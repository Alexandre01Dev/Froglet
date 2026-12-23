// Draws the programs `frog dew` writes on the graphics cards of a Mac, away from any window, for tests/dew.sh.
//
//   cards check <file.spv>...                 the words are right SPIR-V; the text for Metal compiles; the text for
//                                             Direct3D is written (nothing here can compile it)
//   cards draw <metal|vulkan|opengl> <base> <out.rgba> <size> [name=n,n,...]...
//                                             a ground of 200 x 200 squares, <base>.vert(.spv) and <base>.frag(.spv)
//   cards draw <engine-metal|engine-vulkan|engine-opengl> ...
//                                             the same, drawn by the engine whose library DEW_ENGINE names, in a hidden
//                                             window: its own translation, layouts, pipelines and read back
//   cards same <a.rgba> <b.rgba> <most>       the largest difference, and an error above <most>
//
// The rows of every picture start at the bottom, as OpenGL's do.
#import <Metal/Metal.h>
#define GL_SILENCE_DEPRECATION
#include <OpenGL/OpenGL.h>
#include <OpenGL/gl3.h>
#include <vulkan/vulkan.h>
#include <spirv_cross/spirv_glsl.hpp>
#include <spirv_cross/spirv_hlsl.hpp>
#include <spirv_cross/spirv_msl.hpp>
#include <cmath>
#include <dlfcn.h>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <map>
#include <sstream>
#include <string>
#include <vector>

// The part of the public validator this file uses (spirv-tools, libspirv.h).
extern "C" {
typedef struct spv_context_t* spv_context;
typedef struct spv_position_t { size_t line, column, index; } spv_position_t;
typedef struct spv_diagnostic_t { spv_position_t position; char* error; bool isTextSource; }* spv_diagnostic;
spv_context spvContextCreate(int env);
void spvContextDestroy(spv_context);
int spvValidateBinary(const spv_context, const uint32_t* words, const size_t count, spv_diagnostic* diagnostic);
}

using Words = std::vector<uint32_t>;
using Values = std::map<std::string, std::vector<float>>;

static void fail(const std::string& why) {
    fprintf(stderr, "%s\n", why.c_str());
    exit(1);
}

static std::string readText(const std::string& path) {
    std::ifstream in(path, std::ios::binary);
    if (!in) fail("cannot read " + path);
    std::stringstream all;
    all << in.rdbuf();
    return all.str();
}

static Words readWords(const std::string& path) {
    std::string bytes = readText(path);
    Words words(bytes.size() / 4);
    memcpy(words.data(), bytes.data(), words.size() * 4);
    return words;
}

static void validate(const std::string& path, const Words& words) {
    spv_context context = spvContextCreate(0);  // universal 1.0
    spv_diagnostic said = nullptr;
    if (spvValidateBinary(context, words.data(), words.size(), &said) != 0)
        fail(path + ": word " + std::to_string(said ? said->position.index : 0) + ": " + (said ? said->error : "not right"));
    context = spvContextCreate(1);              // Vulkan 1.0
    if (spvValidateBinary(context, words.data(), words.size(), &said) != 0)
        fail(path + ": for Vulkan, word " + std::to_string(said ? said->position.index : 0) + ": " + (said ? said->error : "not right"));
}

static bool isVertex(const Words& words) {
    spirv_cross::Compiler c(words);
    return c.get_execution_model() == spv::ExecutionModelVertex;
}

static std::string metalText(const Words& words) {
    spirv_cross::CompilerMSL msl(words);
    auto o = msl.get_msl_options();
    o.set_msl_version(2, 1);
    o.enable_decoration_binding = false;
    msl.set_msl_options(o);
    auto common = msl.get_common_options();
    common.vertex.flip_vert_y = true;
    common.vertex.fixup_clipspace = true;
    msl.set_common_options(common);
    auto stage = msl.get_execution_model();
    auto resources = msl.get_shader_resources();
    for (auto* list : {&resources.uniform_buffers, &resources.sampled_images})
        for (auto& r : *list) {
            spirv_cross::MSLResourceBinding b;
            b.stage = stage;
            b.desc_set = 0;
            b.binding = msl.get_decoration(r.id, spv::DecorationBinding);
            b.msl_buffer = b.msl_texture = b.msl_sampler = b.binding;
            msl.add_msl_resource_binding(b);
        }
    return msl.compile();
}

static std::string directText(const Words& words) {
    spirv_cross::CompilerHLSL hlsl(words);
    auto o = hlsl.get_hlsl_options();
    o.shader_model = 60;
    hlsl.set_hlsl_options(o);
    auto common = hlsl.get_common_options();
    common.vertex.flip_vert_y = true;
    common.vertex.fixup_clipspace = true;
    hlsl.set_common_options(common);
    return hlsl.compile();
}

static id<MTLLibrary> metalLibrary(id<MTLDevice> device, const std::string& text, const std::string& path) {
    NSError* error = nil;
    id<MTLLibrary> library = [device newLibraryWithSource:[NSString stringWithUTF8String:text.c_str()] options:nil error:&error];
    if (!library) fail(path + ": Metal refuses its text: " + error.localizedDescription.UTF8String + "\n" + text);
    return library;
}

// ==== the ground and its values ====

struct Ground {
    std::vector<float> points, normals, corners;
    std::vector<uint32_t> indices;
    Ground() {
        const int n = 200;
        for (int y = 0; y <= n; y++)
            for (int x = 0; x <= n; x++) {
                points.insert(points.end(), {x / (float)n * 4 - 2, 0, y / (float)n * 4 - 2});
                normals.insert(normals.end(), {0, 1, 0});
                corners.insert(corners.end(), {x / (float)n, y / (float)n});
            }
        for (uint32_t y = 0; y < n; y++)
            for (uint32_t x = 0; x < n; x++) {
                uint32_t a = y * (n + 1) + x;
                indices.insert(indices.end(), {a, a + n + 1, a + 1, a + 1, a + n + 1, a + n + 2});
            }
    }
};

static std::vector<float> camera() {
    auto mul = [](const double* a, const double* b, double* o) {
        for (int c = 0; c < 4; c++)
            for (int r = 0; r < 4; r++) {
                o[c * 4 + r] = 0;
                for (int k = 0; k < 4; k++) o[c * 4 + r] += a[k * 4 + r] * b[c * 4 + k];
            }
    };
    const double near = 0.1, far = 20, c = cos(0.85), s = sin(0.85);
    double lens[16] = {1.5, 0, 0, 0, 0, 1.5, 0, 0, 0, 0, (far + near) / (near - far), -1, 0, 0, 2 * far * near / (near - far), 0};
    double back[16] = {1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, -3, 1}, turn[16] = {1, 0, 0, 0, 0, c, s, 0, 0, -s, c, 0, 0, 0, 0, 1};
    double view[16], all[16];
    mul(back, turn, view);
    mul(lens, view, all);
    return std::vector<float>(all, all + 16);
}

/// The bytes of the block, by the names and places the words carry.
static std::vector<uint8_t> blockOf(const Words& words, const Values& values) {
    spirv_cross::Compiler c(words);
    auto blocks = c.get_shader_resources().uniform_buffers;
    if (blocks.empty()) return std::vector<uint8_t>(16);
    auto& type = c.get_type(blocks[0].base_type_id);
    std::vector<uint8_t> bytes((c.get_declared_struct_size(type) + 15) / 16 * 16);
    for (uint32_t i = 0; i < type.member_types.size(); i++) {
        auto found = values.find(c.get_member_name(blocks[0].base_type_id, i));
        if (found != values.end()) memcpy(bytes.data() + c.type_struct_member_offset(type, i), found->second.data(), found->second.size() * 4);
    }
    return bytes;
}

static void save(const std::string& path, const uint8_t* bytes, size_t size) {
    std::ofstream(path, std::ios::binary).write((const char*)bytes, size);
}

// ==== Metal ====

static void drawMetal(const std::string& base, const std::string& out, uint32_t size, const Values& values) {
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
    if (!device) fail("no Metal here");
    Ground ground;
    Words vertex = readWords(base + ".vert.spv"), pixel = readWords(base + ".frag.spv");
    MTLRenderPipelineDescriptor* form = [MTLRenderPipelineDescriptor new];
    form.vertexFunction = [metalLibrary(device, metalText(vertex), base) newFunctionWithName:@"main0"];
    form.fragmentFunction = [metalLibrary(device, metalText(pixel), base) newFunctionWithName:@"main0"];
    MTLVertexDescriptor* points = [MTLVertexDescriptor new];
    for (int i = 0; i < 3; i++) {
        points.attributes[i].format = i == 2 ? MTLVertexFormatFloat2 : MTLVertexFormatFloat3;
        points.attributes[i].bufferIndex = 20 + i;
        points.layouts[20 + i].stride = i == 2 ? 8 : 12;
    }
    form.vertexDescriptor = points;
    form.colorAttachments[0].pixelFormat = MTLPixelFormatRGBA8Unorm;
    form.depthAttachmentPixelFormat = MTLPixelFormatDepth32Float;
    NSError* error = nil;
    id<MTLRenderPipelineState> pipeline = [device newRenderPipelineStateWithDescriptor:form error:&error];
    if (!pipeline) fail(base + ": " + error.localizedDescription.UTF8String);
    auto image = [&](MTLPixelFormat format, MTLStorageMode mode) {
        MTLTextureDescriptor* d = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:format width:size height:size mipmapped:NO];
        d.usage = MTLTextureUsageRenderTarget;
        d.storageMode = mode;
        return [device newTextureWithDescriptor:d];
    };
    id<MTLTexture> color = image(MTLPixelFormatRGBA8Unorm, MTLStorageModeShared), depth = image(MTLPixelFormatDepth32Float, MTLStorageModePrivate);
    MTLRenderPassDescriptor* pass = [MTLRenderPassDescriptor renderPassDescriptor];
    pass.colorAttachments[0].texture = color;
    pass.colorAttachments[0].loadAction = MTLLoadActionClear;
    pass.colorAttachments[0].storeAction = MTLStoreActionStore;
    pass.colorAttachments[0].clearColor = MTLClearColorMake(0.06, 0.08, 0.1, 1);
    pass.depthAttachment.texture = depth;
    pass.depthAttachment.clearDepth = 1;
    MTLDepthStencilDescriptor* near = [MTLDepthStencilDescriptor new];
    near.depthCompareFunction = MTLCompareFunctionLess;
    near.depthWriteEnabled = YES;
    id<MTLCommandBuffer> commands = [[device newCommandQueue] commandBuffer];
    id<MTLRenderCommandEncoder> e = [commands renderCommandEncoderWithDescriptor:pass];
    [e setRenderPipelineState:pipeline];
    [e setDepthStencilState:[device newDepthStencilStateWithDescriptor:near]];
    auto buffer = [&](const void* data, size_t bytes) { return [device newBufferWithBytes:data length:bytes options:MTLResourceStorageModeShared]; };
    auto block = blockOf(vertex, values);
    [e setVertexBuffer:buffer(block.data(), block.size()) offset:0 atIndex:0];
    [e setFragmentBuffer:buffer(block.data(), block.size()) offset:0 atIndex:0];
    [e setVertexBuffer:buffer(ground.points.data(), ground.points.size() * 4) offset:0 atIndex:20];
    [e setVertexBuffer:buffer(ground.normals.data(), ground.normals.size() * 4) offset:0 atIndex:21];
    [e setVertexBuffer:buffer(ground.corners.data(), ground.corners.size() * 4) offset:0 atIndex:22];
    [e drawIndexedPrimitives:MTLPrimitiveTypeTriangle indexCount:ground.indices.size() indexType:MTLIndexTypeUInt32
                 indexBuffer:buffer(ground.indices.data(), ground.indices.size() * 4) indexBufferOffset:0];
    [e endEncoding];
    [commands commit];
    [commands waitUntilCompleted];
    if (commands.error) fail(commands.error.localizedDescription.UTF8String);
    std::vector<uint8_t> picture(size * size * 4);
    [color getBytes:picture.data() bytesPerRow:size * 4 fromRegion:MTLRegionMake2D(0, 0, size, size) mipmapLevel:0];
    save(out, picture.data(), picture.size());
}

// ==== OpenGL ====

static GLuint glStage(GLenum kind, const std::string& path) {
    std::string text = readText(path);
    const char* start = text.c_str();
    GLuint shader = glCreateShader(kind);
    glShaderSource(shader, 1, &start, nullptr);
    glCompileShader(shader);
    GLint good = 0;
    glGetShaderiv(shader, GL_COMPILE_STATUS, &good);
    if (!good) {
        char log[4096];
        glGetShaderInfoLog(shader, sizeof log, nullptr, log);
        fail(path + ": " + log);
    }
    return shader;
}

static void drawOpenGl(const std::string& base, const std::string& out, uint32_t size, const Values& values) {
    CGLPixelFormatAttribute wanted[] = {kCGLPFAOpenGLProfile, (CGLPixelFormatAttribute)kCGLOGLPVersion_3_2_Core, (CGLPixelFormatAttribute)0};
    CGLPixelFormatObj format;
    GLint count;
    CGLContextObj context;
    CGLChoosePixelFormat(wanted, &format, &count);
    if (!format || CGLCreateContext(format, nullptr, &context) != kCGLNoError) fail("no OpenGL here");
    CGLSetCurrentContext(context);
    GLuint program = glCreateProgram();
    glAttachShader(program, glStage(GL_VERTEX_SHADER, base + ".vert"));
    glAttachShader(program, glStage(GL_FRAGMENT_SHADER, base + ".frag"));
    glLinkProgram(program);
    GLint good = 0;
    glGetProgramiv(program, GL_LINK_STATUS, &good);
    if (!good) {
        char log[4096];
        glGetProgramInfoLog(program, sizeof log, nullptr, log);
        fail(base + ": " + log);
    }
    GLuint images[2], target, points, buffers[5];
    glGenTextures(2, images);
    for (int i = 0; i < 2; i++) {
        glBindTexture(GL_TEXTURE_2D, images[i]);
        glTexImage2D(GL_TEXTURE_2D, 0, i ? GL_DEPTH_COMPONENT32F : GL_RGBA8, size, size, 0, i ? GL_DEPTH_COMPONENT : GL_RGBA, i ? GL_FLOAT : GL_UNSIGNED_BYTE, nullptr);
        glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
    }
    glGenFramebuffers(1, &target);
    glBindFramebuffer(GL_FRAMEBUFFER, target);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, images[0], 0);
    glFramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, images[1], 0);
    Ground ground;
    glGenVertexArrays(1, &points);
    glBindVertexArray(points);
    glGenBuffers(5, buffers);
    const std::vector<float>* lists[] = {&ground.points, &ground.normals, &ground.corners};
    for (int i = 0; i < 3; i++) {
        glBindBuffer(GL_ARRAY_BUFFER, buffers[i]);
        glBufferData(GL_ARRAY_BUFFER, lists[i]->size() * 4, lists[i]->data(), GL_STATIC_DRAW);
        glEnableVertexAttribArray(i);
        glVertexAttribPointer(i, i == 2 ? 2 : 3, GL_FLOAT, GL_FALSE, 0, nullptr);
    }
    glBindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffers[3]);
    glBufferData(GL_ELEMENT_ARRAY_BUFFER, ground.indices.size() * 4, ground.indices.data(), GL_STATIC_DRAW);
    GLint blockSize = 0;
    glGetActiveUniformBlockiv(program, 0, GL_UNIFORM_BLOCK_DATA_SIZE, &blockSize);
    std::vector<uint8_t> block(blockSize);
    for (auto& [name, numbers] : values) {
        const char* text = name.c_str();
        GLuint index;
        GLint place;
        glGetUniformIndices(program, 1, &text, &index);
        if (index == GL_INVALID_INDEX) continue;
        glGetActiveUniformsiv(program, 1, &index, GL_UNIFORM_OFFSET, &place);
        memcpy(block.data() + place, numbers.data(), numbers.size() * 4);
    }
    glBindBuffer(GL_UNIFORM_BUFFER, buffers[4]);
    glBufferData(GL_UNIFORM_BUFFER, blockSize, block.data(), GL_STATIC_DRAW);
    glBindBufferBase(GL_UNIFORM_BUFFER, 0, buffers[4]);
    glUniformBlockBinding(program, 0, 0);
    glViewport(0, 0, size, size);
    glEnable(GL_DEPTH_TEST);
    glClearColor(0.06f, 0.08f, 0.1f, 1);
    glClear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
    glUseProgram(program);
    glDrawElements(GL_TRIANGLES, (GLsizei)ground.indices.size(), GL_UNSIGNED_INT, nullptr);
    std::vector<uint8_t> picture(size * size * 4);
    glReadPixels(0, 0, size, size, GL_RGBA, GL_UNSIGNED_BYTE, picture.data());
    if (GLenum e = glGetError()) fail("OpenGL error " + std::to_string(e));
    save(out, picture.data(), picture.size());
}

// ==== Vulkan ====

#define VK(call) do { VkResult r = (call); if (r != VK_SUCCESS) fail(std::string(#call) + ": " + std::to_string(r)); } while (0)

struct Card {
    VkPhysicalDevice physical;
    VkDevice device;
    uint32_t memoryType(uint32_t allowed, VkMemoryPropertyFlags wanted) {
        VkPhysicalDeviceMemoryProperties all;
        vkGetPhysicalDeviceMemoryProperties(physical, &all);
        for (uint32_t i = 0; i < all.memoryTypeCount; i++)
            if ((allowed >> i & 1) && (all.memoryTypes[i].propertyFlags & wanted) == wanted) return i;
        fail("no memory of the wanted kind");
        return 0;
    }
    VkBuffer buffer(const void* data, size_t bytes, VkBufferUsageFlags usage, VkDeviceMemory* memory) {
        VkBufferCreateInfo info{VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO};
        info.size = bytes;
        info.usage = usage;
        VkBuffer made;
        VK(vkCreateBuffer(device, &info, nullptr, &made));
        VkMemoryRequirements needs;
        vkGetBufferMemoryRequirements(device, made, &needs);
        VkMemoryAllocateInfo a{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO};
        a.allocationSize = needs.size;
        a.memoryTypeIndex = memoryType(needs.memoryTypeBits, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT);
        VK(vkAllocateMemory(device, &a, nullptr, memory));
        VK(vkBindBufferMemory(device, made, *memory, 0));
        if (data) {
            void* at;
            VK(vkMapMemory(device, *memory, 0, bytes, 0, &at));
            memcpy(at, data, bytes);
            vkUnmapMemory(device, *memory);
        }
        return made;
    }
    VkImageView image(uint32_t size, VkFormat format, VkImageUsageFlags usage, VkImageAspectFlags aspect, VkImage* made) {
        VkImageCreateInfo info{VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO};
        info.imageType = VK_IMAGE_TYPE_2D;
        info.format = format;
        info.extent = {size, size, 1};
        info.mipLevels = info.arrayLayers = 1;
        info.samples = VK_SAMPLE_COUNT_1_BIT;
        info.usage = usage;
        VK(vkCreateImage(device, &info, nullptr, made));
        VkMemoryRequirements needs;
        vkGetImageMemoryRequirements(device, *made, &needs);
        VkMemoryAllocateInfo a{VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO};
        a.allocationSize = needs.size;
        a.memoryTypeIndex = memoryType(needs.memoryTypeBits, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
        VkDeviceMemory memory;
        VK(vkAllocateMemory(device, &a, nullptr, &memory));
        VK(vkBindImageMemory(device, *made, memory, 0));
        VkImageViewCreateInfo v{VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO};
        v.image = *made;
        v.viewType = VK_IMAGE_VIEW_TYPE_2D;
        v.format = format;
        v.subresourceRange = {aspect, 0, 1, 0, 1};
        VkImageView view;
        VK(vkCreateImageView(device, &v, nullptr, &view));
        return view;
    }
};

static void drawVulkan(const std::string& base, const std::string& out, uint32_t size, const Values& values) {
    const char* instanceNames[] = {VK_KHR_PORTABILITY_ENUMERATION_EXTENSION_NAME, VK_KHR_GET_PHYSICAL_DEVICE_PROPERTIES_2_EXTENSION_NAME};
    VkApplicationInfo app{VK_STRUCTURE_TYPE_APPLICATION_INFO};
    app.apiVersion = VK_API_VERSION_1_1;
    VkInstanceCreateInfo wanted{VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO};
    wanted.flags = VK_INSTANCE_CREATE_ENUMERATE_PORTABILITY_BIT_KHR;
    wanted.pApplicationInfo = &app;
    wanted.enabledExtensionCount = 2;
    wanted.ppEnabledExtensionNames = instanceNames;
    VkInstance instance;
    VK(vkCreateInstance(&wanted, nullptr, &instance));
    Card card;
    uint32_t one = 1;
    vkEnumeratePhysicalDevices(instance, &one, &card.physical);
    if (!one) fail("no Vulkan here");
    uint32_t count = 0;
    vkEnumerateDeviceExtensionProperties(card.physical, nullptr, &count, nullptr);
    std::vector<VkExtensionProperties> has(count);
    vkEnumerateDeviceExtensionProperties(card.physical, nullptr, &count, has.data());
    std::vector<const char*> names;
    bool clip = false;
    for (auto& e : has) {
        if (!strcmp(e.extensionName, "VK_KHR_portability_subset")) names.push_back("VK_KHR_portability_subset");
        if (!strcmp(e.extensionName, "VK_EXT_depth_clip_control")) names.push_back("VK_EXT_depth_clip_control"), clip = true;
    }
    float urgent = 1;
    VkDeviceQueueCreateInfo queueInfo{VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO};
    queueInfo.queueCount = 1;
    queueInfo.pQueuePriorities = &urgent;
    VkPhysicalDeviceDepthClipControlFeaturesEXT clipping{VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DEPTH_CLIP_CONTROL_FEATURES_EXT};
    clipping.depthClipControl = VK_TRUE;
    VkDeviceCreateInfo deviceInfo{VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO};
    deviceInfo.pNext = clip ? &clipping : nullptr;
    deviceInfo.queueCreateInfoCount = 1;
    deviceInfo.pQueueCreateInfos = &queueInfo;
    deviceInfo.enabledExtensionCount = (uint32_t)names.size();
    deviceInfo.ppEnabledExtensionNames = names.data();
    VK(vkCreateDevice(card.physical, &deviceInfo, nullptr, &card.device));
    VkQueue queue;
    vkGetDeviceQueue(card.device, 0, 0, &queue);

    VkImage colorImage, depthImage;
    VkImageView views[2] = {card.image(size, VK_FORMAT_R8G8B8A8_UNORM, VK_IMAGE_USAGE_COLOR_ATTACHMENT_BIT | VK_IMAGE_USAGE_TRANSFER_SRC_BIT, VK_IMAGE_ASPECT_COLOR_BIT, &colorImage),
                            card.image(size, VK_FORMAT_D32_SFLOAT, VK_IMAGE_USAGE_DEPTH_STENCIL_ATTACHMENT_BIT, VK_IMAGE_ASPECT_DEPTH_BIT, &depthImage)};
    VkAttachmentDescription kinds[2]{};
    kinds[0] = {0, VK_FORMAT_R8G8B8A8_UNORM, VK_SAMPLE_COUNT_1_BIT, VK_ATTACHMENT_LOAD_OP_CLEAR, VK_ATTACHMENT_STORE_OP_STORE, VK_ATTACHMENT_LOAD_OP_DONT_CARE, VK_ATTACHMENT_STORE_OP_DONT_CARE, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL};
    kinds[1] = {0, VK_FORMAT_D32_SFLOAT, VK_SAMPLE_COUNT_1_BIT, VK_ATTACHMENT_LOAD_OP_CLEAR, VK_ATTACHMENT_STORE_OP_DONT_CARE, VK_ATTACHMENT_LOAD_OP_DONT_CARE, VK_ATTACHMENT_STORE_OP_DONT_CARE, VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL};
    VkAttachmentReference colorAt{0, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL}, depthAt{1, VK_IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL};
    VkSubpassDescription sub{};
    sub.colorAttachmentCount = 1;
    sub.pColorAttachments = &colorAt;
    sub.pDepthStencilAttachment = &depthAt;
    VkRenderPassCreateInfo passInfo{VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO};
    passInfo.attachmentCount = 2;
    passInfo.pAttachments = kinds;
    passInfo.subpassCount = 1;
    passInfo.pSubpasses = &sub;
    VkRenderPass pass;
    VK(vkCreateRenderPass(card.device, &passInfo, nullptr, &pass));
    VkFramebufferCreateInfo frameInfo{VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO};
    frameInfo.renderPass = pass;
    frameInfo.attachmentCount = 2;
    frameInfo.pAttachments = views;
    frameInfo.width = frameInfo.height = size;
    frameInfo.layers = 1;
    VkFramebuffer frame;
    VK(vkCreateFramebuffer(card.device, &frameInfo, nullptr, &frame));

    VkDescriptorSetLayoutBinding binding{0, VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1, VK_SHADER_STAGE_ALL_GRAPHICS, nullptr};
    VkDescriptorSetLayoutCreateInfo setInfo{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO};
    setInfo.bindingCount = 1;
    setInfo.pBindings = &binding;
    VkDescriptorSetLayout setForm;
    VK(vkCreateDescriptorSetLayout(card.device, &setInfo, nullptr, &setForm));
    VkPipelineLayoutCreateInfo layoutInfo{VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO};
    layoutInfo.setLayoutCount = 1;
    layoutInfo.pSetLayouts = &setForm;
    VkPipelineLayout layout;
    VK(vkCreatePipelineLayout(card.device, &layoutInfo, nullptr, &layout));
    Words texts[2] = {readWords(base + ".vert.spv"), readWords(base + ".frag.spv")};
    VkPipelineShaderStageCreateInfo stages[2]{};
    for (int i = 0; i < 2; i++) {
        VkShaderModuleCreateInfo m{VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO};
        m.codeSize = texts[i].size() * 4;
        m.pCode = texts[i].data();
        stages[i].sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO;
        stages[i].stage = i ? VK_SHADER_STAGE_FRAGMENT_BIT : VK_SHADER_STAGE_VERTEX_BIT;
        stages[i].pName = "main";
        VK(vkCreateShaderModule(card.device, &m, nullptr, &stages[i].module));
    }
    VkVertexInputBindingDescription streams[3] = {{0, 12, VK_VERTEX_INPUT_RATE_VERTEX}, {1, 12, VK_VERTEX_INPUT_RATE_VERTEX}, {2, 8, VK_VERTEX_INPUT_RATE_VERTEX}};
    VkVertexInputAttributeDescription parts[3] = {{0, 0, VK_FORMAT_R32G32B32_SFLOAT, 0}, {1, 1, VK_FORMAT_R32G32B32_SFLOAT, 0}, {2, 2, VK_FORMAT_R32G32_SFLOAT, 0}};
    VkPipelineVertexInputStateCreateInfo points{VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO, nullptr, 0, 3, streams, 3, parts};
    VkPipelineInputAssemblyStateCreateInfo triangles{VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO, nullptr, 0, VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST, VK_FALSE};
    VkViewport area{0, 0, (float)size, (float)size, 0, 1};
    VkRect2D whole{{0, 0}, {size, size}};
    VkPipelineViewportDepthClipControlCreateInfoEXT minusOne{VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_DEPTH_CLIP_CONTROL_CREATE_INFO_EXT, nullptr, VK_TRUE};
    VkPipelineViewportStateCreateInfo viewport{VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO, clip ? &minusOne : nullptr, 0, 1, &area, 1, &whole};
    VkPipelineRasterizationStateCreateInfo raster{VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO};
    raster.lineWidth = 1;
    VkPipelineMultisampleStateCreateInfo samples{VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO};
    samples.rasterizationSamples = VK_SAMPLE_COUNT_1_BIT;
    VkPipelineDepthStencilStateCreateInfo near{VK_STRUCTURE_TYPE_PIPELINE_DEPTH_STENCIL_STATE_CREATE_INFO};
    near.depthTestEnable = near.depthWriteEnable = VK_TRUE;
    near.depthCompareOp = VK_COMPARE_OP_LESS;
    VkPipelineColorBlendAttachmentState all{};
    all.colorWriteMask = 15;
    VkPipelineColorBlendStateCreateInfo blend{VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO};
    blend.attachmentCount = 1;
    blend.pAttachments = &all;
    VkGraphicsPipelineCreateInfo p{VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO};
    p.stageCount = 2;
    p.pStages = stages;
    p.pVertexInputState = &points;
    p.pInputAssemblyState = &triangles;
    p.pViewportState = &viewport;
    p.pRasterizationState = &raster;
    p.pMultisampleState = &samples;
    p.pDepthStencilState = &near;
    p.pColorBlendState = &blend;
    p.layout = layout;
    p.renderPass = pass;
    VkPipeline pipeline;
    VK(vkCreateGraphicsPipelines(card.device, nullptr, 1, &p, nullptr, &pipeline));

    Ground ground;
    VkDeviceMemory memory;
    VkBuffer lists[3] = {card.buffer(ground.points.data(), ground.points.size() * 4, VK_BUFFER_USAGE_VERTEX_BUFFER_BIT, &memory),
                         card.buffer(ground.normals.data(), ground.normals.size() * 4, VK_BUFFER_USAGE_VERTEX_BUFFER_BIT, &memory),
                         card.buffer(ground.corners.data(), ground.corners.size() * 4, VK_BUFFER_USAGE_VERTEX_BUFFER_BIT, &memory)};
    VkBuffer order = card.buffer(ground.indices.data(), ground.indices.size() * 4, VK_BUFFER_USAGE_INDEX_BUFFER_BIT, &memory);
    auto bytes = blockOf(texts[0], values);
    VkBuffer block = card.buffer(bytes.data(), bytes.size(), VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT, &memory);
    VkDescriptorPoolSize room{VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1};
    VkDescriptorPoolCreateInfo poolInfo{VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO, nullptr, 0, 1, 1, &room};
    VkDescriptorPool pool;
    VK(vkCreateDescriptorPool(card.device, &poolInfo, nullptr, &pool));
    VkDescriptorSetAllocateInfo take{VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO, nullptr, pool, 1, &setForm};
    VkDescriptorSet set;
    VK(vkAllocateDescriptorSets(card.device, &take, &set));
    VkDescriptorBufferInfo range{block, 0, VK_WHOLE_SIZE};
    VkWriteDescriptorSet write{VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET, nullptr, set, 0, 0, 1, VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, nullptr, &range, nullptr};
    vkUpdateDescriptorSets(card.device, 1, &write, 0, nullptr);

    VkCommandPoolCreateInfo commandInfo{VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO};
    VkCommandPool commandPool;
    VK(vkCreateCommandPool(card.device, &commandInfo, nullptr, &commandPool));
    VkCommandBufferAllocateInfo c{VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, nullptr, commandPool, VK_COMMAND_BUFFER_LEVEL_PRIMARY, 1};
    VkCommandBuffer commands;
    VK(vkAllocateCommandBuffers(card.device, &c, &commands));
    VkCommandBufferBeginInfo begin{VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO};
    VK(vkBeginCommandBuffer(commands, &begin));
    VkClearValue clear[2]{};
    clear[0].color = {{0.06f, 0.08f, 0.1f, 1}};
    clear[1].depthStencil = {1, 0};
    VkRenderPassBeginInfo start{VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO, nullptr, pass, frame, whole, 2, clear};
    vkCmdBeginRenderPass(commands, &start, VK_SUBPASS_CONTENTS_INLINE);
    vkCmdBindPipeline(commands, VK_PIPELINE_BIND_POINT_GRAPHICS, pipeline);
    vkCmdBindDescriptorSets(commands, VK_PIPELINE_BIND_POINT_GRAPHICS, layout, 0, 1, &set, 0, nullptr);
    VkDeviceSize none[3] = {0, 0, 0};
    vkCmdBindVertexBuffers(commands, 0, 3, lists, none);
    vkCmdBindIndexBuffer(commands, order, 0, VK_INDEX_TYPE_UINT32);
    vkCmdDrawIndexed(commands, (uint32_t)ground.indices.size(), 1, 0, 0, 0);
    vkCmdEndRenderPass(commands);
    VkDeviceMemory pictureMemory;
    VkBuffer picture = card.buffer(nullptr, size * size * 4, VK_BUFFER_USAGE_TRANSFER_DST_BIT, &pictureMemory);
    VkBufferImageCopy copy{};
    copy.imageSubresource = {VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1};
    copy.imageExtent = {size, size, 1};
    vkCmdCopyImageToBuffer(commands, colorImage, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, picture, 1, &copy);
    VK(vkEndCommandBuffer(commands));
    VkSubmitInfo submit{VK_STRUCTURE_TYPE_SUBMIT_INFO};
    submit.commandBufferCount = 1;
    submit.pCommandBuffers = &commands;
    VK(vkQueueSubmit(queue, 1, &submit, VK_NULL_HANDLE));
    VK(vkQueueWaitIdle(queue));
    void* at;
    VK(vkMapMemory(card.device, pictureMemory, 0, VK_WHOLE_SIZE, 0, &at));
    save(out, (const uint8_t*)at, size * size * 4);
}

// ==== the engine ====

/// What engine.h declares, for the calls made here.
struct EngineAttribute {
    unsigned location, count;
    int stride, offset;
    unsigned divisor;
};

static void* engineLibrary;

template <typename Function>
static Function* engine(const char* name) {
    void* found = dlsym(engineLibrary, name);
    if (!found) fail(std::string("the engine has no ") + name);
    return (Function*)found;
}

/// The rows of a 24-bit BMP, bottom first, as three numbers a pixel.
static std::vector<uint8_t> rowsOf(const std::string& path, uint32_t size) {
    std::string file = readText(path);
    size_t row = (size * 3 + 3) / 4 * 4;
    if (file.size() < 54 + row * size) fail(path + ": the engine wrote no picture");
    std::vector<uint8_t> rows;
    for (uint32_t y = 0; y < size; y++) rows.insert(rows.end(), file.begin() + 54 + y * row, file.begin() + 54 + y * row + size * 3);
    return rows;
}

static void drawEngine(int kind, const std::string& base, const std::string& out, uint32_t size, const Values& values) {
    const char* library = getenv("DEW_ENGINE");
    if (!library) fail("DEW_ENGINE does not name the engine's library");
    engineLibrary = dlopen(library, RTLD_NOW | RTLD_LOCAL);
    if (!engineLibrary) fail(dlerror());
    // No menu bar: the program stays out of the Dock and never comes to the front.
    engine<void(int, int)>("glfwInitHint")(0x00051002, 0);
    engine<void(int)>("engine_set_threading_mode")(1);
    engine<void(int)>("engine_request_backend")(kind);
    if (!engine<int()>("engine_init")()) fail("the engine does not start");
    engine<void(int)>("window_set_hidden_hint")(1);
    int window = engine<int(int, int, const char*, int)>("window_create")(64, 64, "cards", 0);
    if (window < 0) fail("the engine opens no window");
    if (engine<int()>("engine_backend_kind")() != kind) fail("the engine chose another backend");
    engine<int(int)>("render_make_context_current")(window);
    std::string vertex = readText(base + ".vert"), pixel = readText(base + ".frag");
    Words vertexWords = readWords(base + ".vert.spv"), pixelWords = readWords(base + ".frag.spv");
    int shader = engine<int(const char*, const char*, const unsigned*, int, const unsigned*, int, int)>("create_shader_spirv")(
        vertex.c_str(), pixel.c_str(), vertexWords.data(), (int)vertexWords.size(), pixelWords.data(), (int)pixelWords.size(), window);
    if (shader <= 0) fail(base + ": the engine refuses the shader");
    spirv_cross::Compiler c(vertexWords);
    std::string blockName = c.get_shader_resources().uniform_buffers[0].name;
    engine<void(int, const char*, unsigned, int)>("shader_bind_uniform_block")(shader, blockName.c_str(), 0, window);
    std::vector<uint8_t> block = blockOf(vertexWords, values), other = blockOf(pixelWords, values);
    if (other.size() > block.size()) block = other;
    unsigned buffer = engine<unsigned(unsigned, unsigned, int)>("create_uniform_buffer")((unsigned)block.size(), 0, window);
    Ground ground;
    std::vector<float> all;
    for (size_t i = 0; i < ground.corners.size() / 2; i++) {
        all.insert(all.end(), &ground.points[i * 3], &ground.points[i * 3] + 3);
        all.insert(all.end(), &ground.normals[i * 3], &ground.normals[i * 3] + 3);
        all.insert(all.end(), &ground.corners[i * 2], &ground.corners[i * 2] + 2);
    }
    unsigned points = engine<unsigned(float*, int, int)>("buffer_create")(all.data(), (int)all.size(), window);
    unsigned indices = engine<unsigned(unsigned*, int, int)>("index_buffer_create")(ground.indices.data(), (int)ground.indices.size(), window);
    const EngineAttribute attributes[] = {{0, 3, 8, 0, 0}, {1, 3, 8, 3, 0}, {2, 2, 8, 6, 0}};
    unsigned layout = engine<unsigned(unsigned, const EngineAttribute*, int, int)>("vertex_layout_create")(points, attributes, 3, window);
    engine<void(unsigned, unsigned, int)>("vertex_layout_set_index_buffer")(layout, indices, window);
    unsigned pipeline = engine<unsigned(int, bool, bool, int, int, int, int)>("create_pipeline_ex")(0, true, true, 0, 0x1B02, 0, window);
    unsigned target = 0, color = 0, depth = 0;
    if (engine<int(int, int, int, int, int, unsigned*, unsigned*, unsigned*)>("engine_create_render_target_ex")(size, size, 1, 1, 1, &target, &color, &depth) != 0) fail("the engine makes no target");
    // Drawn once for each reading: on Vulkan a reading ends the frame, and a second one finds nothing.
    for (const char* reading : {"engine_debug_capture_framebuffer", "engine_debug_capture_alpha"}) {
        engine<void(unsigned, int, int, unsigned, float, float, float, float, float)>("render_target_push_rt")(target, size, size, 3, 0.06f, 0.08f, 0.1f, 1, 1);
        engine<void(unsigned)>("bind_pipeline_rt")(pipeline);
        engine<void(int)>("use_shader_rt")(shader);
        engine<void(unsigned, const void*, unsigned)>("update_uniform_buffer_rt")(buffer, block.data(), (unsigned)block.size());
        engine<void(unsigned)>("vertex_layout_bind_rt")(layout);
        engine<void(int, int, unsigned, size_t)>("draw_elements_rt")(4, (int)ground.indices.size(), 0x1405, 0);
        std::string file = out + (std::string(reading).back() == 'a' ? ".alpha.bmp" : ".bmp");
        if (engine<int(const char*, int, int)>(reading)(file.c_str(), size, size) != 0) fail("the engine reads nothing back");
        engine<void()>("render_target_pop_rt")();
    }
    std::vector<uint8_t> rgb = rowsOf(out + ".bmp", size), alpha = rowsOf(out + ".alpha.bmp", size), picture;
    for (size_t i = 0; i < rgb.size(); i += 3) picture.insert(picture.end(), {rgb[i + 2], rgb[i + 1], rgb[i], alpha[i]});
    save(out, picture.data(), picture.size());
    engine<void(int)>("window_destroy")(window);
}

int main(int argc, char** argv) {
    @autoreleasepool {
        std::string what = argc > 1 ? argv[1] : "";
        try {
            if (what == "check") {
                id<MTLDevice> device = MTLCreateSystemDefaultDevice();
                for (int i = 2; i < argc; i++) {
                    Words words = readWords(argv[i]);
                    validate(argv[i], words);
                    std::string metal = metalText(words), direct = directText(words);
                    metalLibrary(device, metal, argv[i]);
                    std::ofstream(std::string(argv[i]) + ".metal") << metal;
                    std::ofstream(std::string(argv[i]) + ".hlsl") << direct;
                    printf("%s: %zu words, %s stage, right\n", argv[i], words.size(), isVertex(words) ? "vertex" : "pixel");
                }
                return 0;
            }
            if (what == "draw" && argc > 5) {
                std::string card = argv[2];
                Values values;
                values["dewCamera"] = camera();
                values["dewModel"] = {1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1};
                values["dewSize"] = {(float)atoi(argv[5]), (float)atoi(argv[5])};
                for (int i = 6; i < argc; i++) {
                    std::string pair = argv[i];
                    size_t equal = pair.find('=');
                    std::stringstream numbers(pair.substr(equal + 1));
                    std::string number;
                    while (std::getline(numbers, number, ',')) values[pair.substr(0, equal)].push_back(strtof(number.c_str(), nullptr));
                }
                if (card.rfind("engine-", 0) == 0) {
                    drawEngine(card == "engine-metal" ? 2 : card == "engine-vulkan" ? 1 : 0, argv[3], argv[4], atoi(argv[5]), values);
                    return 0;
                }
                (card == "metal" ? drawMetal : card == "vulkan" ? drawVulkan : drawOpenGl)(argv[3], argv[4], atoi(argv[5]), values);
                return 0;
            }
            if (what == "same" && argc > 4) {
                std::string a = readText(argv[2]), b = readText(argv[3]);
                if (a.size() != b.size()) fail("the pictures do not have the same size");
                int most = 0;
                size_t count = 0;
                for (size_t i = 0; i < a.size(); i++) {
                    int d = abs((int)(uint8_t)a[i] - (int)(uint8_t)b[i]);
                    count += d > 0;
                    most = std::max(most, d);
                }
                printf("most %d, %.3f%% of the numbers differ\n", most, 100.0 * count / a.size());
                return most > atoi(argv[4]) ? 1 : 0;
            }
        } catch (const std::exception& e) {
            fail(e.what());
        }
        fail("cards check|draw|same ...");
    }
}
