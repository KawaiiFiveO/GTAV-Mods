// Debug: a few frames' depth buffers and draws on the back buffer on Direct3D 12, written to DriftPhysicsV-trace.txt beside
// the game.

#pragma once

#include <reshade.hpp>

#include <algorithm>
#include <atomic>
#include <cstdarg>
#include <cstdio>
#include <fstream>
#include <map>
#include <mutex>
#include <string>

#include "CommandState.hpp"

class trace
{
    static constexpr size_t MostBytes = 32 * 1024 * 1024;
    static constexpr int Frames = 5;
    int frames_left = 0;
    // Depth buffer bound on each list, and draws and vertices with it since it was bound.
    struct depth_use { reshade::api::resource depth = { 0 }; uint32_t draws = 0; uint64_t vertices = 0; };
    std::map<uint64_t, depth_use> uses;
    std::atomic<bool> tracing = false;
    std::mutex mutex;
    std::string text;

    void add(const char *format, ...)
    {
        char line[512];
        va_list args;
        va_start(args, format);
        std::vsnprintf(line, sizeof(line), format, args);
        va_end(args);
        text += line;
    }

    void add_hex(const uint8_t *bytes, uint32_t size)
    {
        for (uint32_t i = 0; i < size; ++i)
            add(i % 4 == 0 ? " %02x" : "%02x", bytes[i]);
    }

public:
    bool on() const { return tracing.load(); }

    void start()
    {
        const std::lock_guard<std::mutex> lock(mutex);
        text.clear();
        uses.clear();
        frames_left = Frames;
        tracing = true;
    }

    // Ends a list's use of its depth buffer, and begins another.
    void depth(reshade::api::command_list *cmd_list, reshade::api::resource resource, bool cleared = false)
    {
        if (!on())
            return;
        const std::lock_guard<std::mutex> lock(mutex);
        depth_use &use = uses[reinterpret_cast<uint64_t>(cmd_list)];
        if (use.depth != 0 && use.draws != 0)
        {
            const reshade::api::resource_desc desc = cmd_list->get_device()->get_resource_desc(use.depth);
            add("  depth %p %ux%u format %u: %u draws, %llu vertices, list %p thread %lu\n", reinterpret_cast<void *>(use.depth.handle), desc.texture.width, desc.texture.height,
                static_cast<uint32_t>(desc.texture.format), use.draws, use.vertices, static_cast<void *>(cmd_list), GetCurrentThreadId());
        }
        use = { resource };
        if (cleared)
            add("  clear depth %p, list %p\n", reinterpret_cast<void *>(resource.handle), static_cast<void *>(cmd_list));
    }

    void count(reshade::api::command_list *cmd_list, uint64_t vertices)
    {
        const std::lock_guard<std::mutex> lock(mutex);
        depth_use &use = uses[reinterpret_cast<uint64_t>(cmd_list)];
        use.draws++;
        use.vertices += vertices;
    }

    void barrier(reshade::api::command_list *cmd_list, uint32_t count, const reshade::api::resource *resources, const reshade::api::resource_usage *from, const reshade::api::resource_usage *to)
    {
        if (!on())
            return;
        reshade::api::device *device = cmd_list->get_device();
        for (uint32_t i = 0; i < count; ++i)
        {
            if (resources[i] == 0)
                continue;
            const reshade::api::resource_desc desc = device->get_resource_desc(resources[i]);
            if (desc.type != reshade::api::resource_type::texture_2d || (desc.usage & reshade::api::resource_usage::depth_stencil) == 0 || desc.texture.width < 1000)
                continue;
            const std::lock_guard<std::mutex> lock(mutex);
            add("  barrier depth %p %x to %x, list %p\n", reinterpret_cast<void *>(resources[i].handle), static_cast<uint32_t>(from[i]), static_cast<uint32_t>(to[i]), static_cast<void *>(cmd_list));
        }
    }

    void execute(reshade::api::command_list *cmd_list)
    {
        if (!on())
            return;
        const std::lock_guard<std::mutex> lock(mutex);
        add("  execute list %p\n", static_cast<void *>(cmd_list));
    }

    // Texture that effects get as depth, once ReShade has chosen it.
    void effects(reshade::api::effect_runtime *runtime)
    {
        if (!on())
            return;
        const auto variable = runtime->find_texture_variable(nullptr, "DepthBufferTex");
        reshade::api::resource_view srv = { 0 }, srgb = { 0 };
        if (variable != 0)
            runtime->get_texture_binding(variable, &srv, &srgb);
        const std::lock_guard<std::mutex> lock(mutex);
        add("  effects begin, depth view %llx, texture %p, thread %lu\n", srv.handle,
            srv != 0 ? reinterpret_cast<void *>(runtime->get_device()->get_resource_from_view(srv).handle) : nullptr, GetCurrentThreadId());
    }

    void draw(reshade::api::command_list *cmd_list, const command_state &state, reshade::api::resource target, bool back_buffer, uint32_t first, uint32_t count,
        const uint8_t *vertices, uint32_t size, bool marker)
    {
        const std::lock_guard<std::mutex> lock(mutex);
        if (!on() || text.size() > MostBytes)
            return;
        reshade::api::device *device = cmd_list->get_device();
        const reshade::api::resource_desc desc = device->get_resource_desc(target);
        add("%s list %p thread %lu target %p %ux%u format %u%s%s pipeline %llx topology %u vertices %u+%u", marker ? "MARKER" : "draw", static_cast<void *>(cmd_list),
            GetCurrentThreadId(), reinterpret_cast<void *>(target.handle), desc.texture.width, desc.texture.height, static_cast<uint32_t>(desc.texture.format),
            back_buffer ? " back buffer" : "", state.in_pass ? state.can_split() ? " in pass" : " in split pass" : "", state.pipeline.handle,
            static_cast<uint32_t>(state.topology), first, count);
        if (!state.vertices.empty() && state.vertices[0].buffer != 0)
        {
            const command_state::vertex_buffer &buffer = state.vertices[0];
            add(" buffer %p heap %u offset %llu stride %u:", reinterpret_cast<void *>(buffer.buffer.handle),
                static_cast<uint32_t>(device->get_resource_desc(buffer.buffer).heap), buffer.offset, buffer.stride);
            // Two vertices' worth.
            add_hex(vertices, std::min(size, 2 * buffer.stride));
        }
        if (back_buffer)
        {
            for (const auto &[param, value] : state.roots[0].params)
            {
                if (value.type == command_state::root_value::constants)
                {
                    add(" | %u constants", param);
                    add_hex(reinterpret_cast<const uint8_t *>(value.values.data()), 4 * static_cast<uint32_t>(std::min<size_t>(value.values.size(), 16)));
                }
                else
                {
                    add(" | %u %s %llx", param, value.type == command_state::root_value::table ? "table" : value.type == command_state::root_value::cbv ? "cbv" :
                        value.type == command_state::root_value::srv ? "srv" : "uav", value.handle);
                }
            }
        }
        text += '\n';
    }

    // At the end of each frame; found is whether it had a marker.
    void present(reshade::api::effect_runtime *runtime, bool found)
    {
        if (!on())
            return;
        const std::lock_guard<std::mutex> lock(mutex);
        add("present, back buffer %u of %u, marker %s, thread %lu\n", runtime->get_current_back_buffer_index(), runtime->get_back_buffer_count(), found ? "found" : "not found",
            GetCurrentThreadId());
        if (--frames_left > 0)
            return;
        tracing = false;
        std::ofstream("DriftPhysicsV-trace.txt", std::ios::binary) << text;
        reshade::log::message(reshade::log::level::info, "Wrote DriftPhysicsV-trace.txt.");
        text.clear();
    }
};
