// ReShade add-on for Direct3D 11, Legacy, and 12, Enhanced: runs ReShade's effects where DriftPhysicsV draws its marker,
// before the HUD. Without a marker in a frame, ReShade runs them at the end of the frame.
//
// The marker is known by its texture's size on 11. On 12, where a draw's textures can't be told, it's known by its vertices'
// color, white with an alpha of 1 of 255.

#include <reshade.hpp>

#include "CommandState.hpp"
#include "DepthTracker.hpp"
#include "Trace.hpp"

#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <mutex>
#include <shared_mutex>
#include <string>
#include <unordered_set>
#include <utility>
#include <vector>

using namespace reshade::api;

extern "C" __declspec(dllexport) const char *NAME = "DriftPhysicsV";
extern "C" __declspec(dllexport) const char *DESCRIPTION = "Runs effects before the HUD, where DriftPhysicsV draws its marker.";

namespace
{
    // Direct3D 11: the marker's texture, wrench in driftgauge.ytd. The gauge draws it too, after the marker.
    constexpr uint32_t MarkerSize = 48;
    // Direct3D 12: the marker's color, 4 bytes with alpha last; how far its corners can be from the middle of the screen, as a
    // share of it; and the most vertices of a sprite, and bytes of a vertex.
    constexpr uint32_t MarkerColor = 0x01FFFFFF;
    constexpr float MarkerReach = 0.01f;
    constexpr uint32_t MostVertices = 6, MostStride = 128;
    // Shared memory with ReShadeMarker.cs, with the game's process ID after its name; ints: version while the add-on works in
    // this game, the script's mode, the count of frames with a marker, and the count of traces asked for.
    constexpr char SharedName[] = "Local\\DriftPhysicsV.Marker.%lu";
    constexpr DWORD SharedBytes = 64;
    constexpr LONG SharedVersion = 1;
    enum mode : LONG { mode_off, mode_run, mode_watch };
    struct shared_data
    {
        volatile LONG version, mode, count, traces;
    };
    constexpr uint32_t ReportFrames = 1000;

    struct __declspec(uuid("5D1C7A52-0C0F-4B7B-9A53-6C0C4E0B7F11")) command_list_data
    {
        // Pixel shader texture slots with the marker's texture, a bit each, for the first 32.
        uint32_t marker_slots = 0;
        resource_view target = { 0 };
        // Direct3D 12 only.
        resource target_resource = { 0 };
        command_state state;
        depth_tracker::list_use depth;
    };

    std::atomic<effect_runtime *> main_runtime = nullptr;
    // Direct3D 11: a marker was found in this frame.
    std::atomic<bool> found = false;
    // Direct3D 12: back buffers with a marker, not shown yet. The game records frames ahead on other threads, at times two before
    // the next is shown, so a frame is known by its back buffer.
    std::mutex marked_mutex;
    std::unordered_set<uint64_t> marked;
    // Held while ReShade presents, and while effects run at a marker on another thread.
    std::timed_mutex runtime_mutex;
    constexpr std::chrono::milliseconds MostWait(20);
    // Set and read by the presenting thread only.
    bool presenting = false, shown_marked = false;

    std::shared_mutex views_mutex;
    std::unordered_set<uint64_t> marker_views;

    HANDLE shared_file = nullptr;
    std::atomic<shared_data *> shared = nullptr;

    // Frames found in the last report starts at a count that can't occur.
    uint32_t frames = 0, frames_found = 0, last_frames_found = ReportFrames + 1;
    std::mutex log_mutex;
    std::string last_target;
    trace frame_trace;
    depth_tracker depths;
    LONG traces_done = 0;

    void log(const char *text)
    {
        reshade::log::message(reshade::log::level::info, text);
    }

    LONG marker_mode()
    {
        const shared_data *data = shared.load();
        return data != nullptr ? data->mode : mode_off;
    }

    void open_shared()
    {
        char name[64];
        std::snprintf(name, sizeof(name), SharedName, GetCurrentProcessId());
        shared_file = CreateFileMappingA(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, SharedBytes, name);
        if (shared_file != nullptr)
            shared = static_cast<shared_data *>(MapViewOfFile(shared_file, FILE_MAP_WRITE, 0, 0, SharedBytes));
        if (shared.load() == nullptr)
            reshade::log::message(reshade::log::level::error, "Shared memory failed; effects run at the end of the frame.");
    }

    void close_shared()
    {
        if (shared_data *data = shared.exchange(nullptr))
        {
            data->version = 0;
            UnmapViewOfFile(data);
        }
        if (shared_file != nullptr)
            CloseHandle(shared_file);
        shared_file = nullptr;
    }

    void share_version(LONG version)
    {
        if (shared_data *data = shared.load())
            data->version = version;
    }

    void report_target(const resource_desc &desc, const char *result)
    {
        char text[256];
        std::snprintf(text, sizeof(text), "Marker on %ux%u, format %u, %u sample(s): %s", desc.texture.width, desc.texture.height,
            static_cast<uint32_t>(desc.texture.format), desc.texture.samples, result);
        const std::lock_guard<std::mutex> lock(log_mutex);
        if (last_target != text)
        {
            last_target = text;
            log(text);
        }
    }

    void on_init_effect_runtime(effect_runtime *runtime)
    {
        const device_api api = runtime->get_device()->get_api();
        if (api != device_api::d3d11 && api != device_api::d3d12)
        {
            log("Only Direct3D 11 and 12 are supported; effects run at the end of the frame.");
            return;
        }
        main_runtime = runtime;
        share_version(SharedVersion);
    }

    void on_destroy_effect_runtime(effect_runtime *runtime)
    {
        effect_runtime *expected = runtime;
        if (main_runtime.compare_exchange_strong(expected, nullptr))
            share_version(0);
        const std::lock_guard<std::mutex> lock(marked_mutex);
        marked.clear();
    }

    void on_init_command_list(command_list *cmd_list)
    {
        cmd_list->create_private_data<command_list_data>();
    }

    void on_destroy_command_list(command_list *cmd_list)
    {
        cmd_list->destroy_private_data<command_list_data>();
    }

    void on_reset_command_list(command_list *cmd_list)
    {
        if (command_list_data *data = cmd_list->get_private_data<command_list_data>())
            *data = {};
    }

    void on_init_resource_view(device *device, resource resource, resource_usage usage, const resource_view_desc &, resource_view view)
    {
        if (resource == 0 || view == 0 || (usage & resource_usage::shader_resource) == 0 || device->get_api() != device_api::d3d11)
            return;
        const resource_desc desc = device->get_resource_desc(resource);
        if (desc.type != resource_type::texture_2d || desc.texture.width != MarkerSize || desc.texture.height != MarkerSize)
            return;
        const std::unique_lock<std::shared_mutex> lock(views_mutex);
        marker_views.insert(view.handle);
    }

    void on_destroy_resource_view(device *device, resource_view view)
    {
        if (device->get_api() != device_api::d3d11)
            return;
        const std::unique_lock<std::shared_mutex> lock(views_mutex);
        marker_views.erase(view.handle);
    }

    bool is_d3d12(command_list *cmd_list) { return cmd_list->get_device()->get_api() == device_api::d3d12; }

    void set_target(command_list *cmd_list, command_list_data &data, resource_view target)
    {
        data.target = target;
        data.target_resource = target != 0 && is_d3d12(cmd_list) ? cmd_list->get_device()->get_resource_from_view(target) : resource { 0 };
    }

    void on_bind_targets(command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view dsv)
    {
        command_list_data *data = cmd_list->get_private_data<command_list_data>();
        if (data == nullptr)
            return;
        set_target(cmd_list, *data, count != 0 ? rtvs[0] : resource_view { 0 });
        if (is_d3d12(cmd_list))
        {
            data->state.targets.assign(rtvs, rtvs + count);
            data->state.depth = dsv;
            data->depth.bound = dsv != 0 ? cmd_list->get_device()->get_resource_from_view(dsv).handle : 0;
            if (frame_trace.on())
                frame_trace.depth(cmd_list, dsv != 0 ? cmd_list->get_device()->get_resource_from_view(dsv) : resource { 0 });
        }
    }

    bool on_begin_pass(command_list *cmd_list, uint32_t count, const render_pass_render_target_desc *rts, const render_pass_depth_stencil_desc *ds, render_pass_flags flags)
    {
        if (command_list_data *data = cmd_list->get_private_data<command_list_data>())
        {
            data->state.begin_pass(count, rts, ds, flags);
            set_target(cmd_list, *data, count != 0 ? rts[0].view : resource_view { 0 });
            if (is_d3d12(cmd_list))
                data->depth.bound = ds != nullptr && ds->view != 0 ? cmd_list->get_device()->get_resource_from_view(ds->view).handle : 0;
            if (is_d3d12(cmd_list) && frame_trace.on())
                frame_trace.depth(cmd_list, ds != nullptr && ds->view != 0 ? cmd_list->get_device()->get_resource_from_view(ds->view) : resource { 0 }, ds != nullptr && ds->depth_load_op == render_pass_load_op::clear);
        }
        return false;
    }

    bool on_end_pass(command_list *cmd_list)
    {
        if (command_list_data *data = cmd_list->get_private_data<command_list_data>())
            data->state.in_pass = false;
        return false;
    }

    void on_barrier(command_list *cmd_list, uint32_t count, const resource *resources, const resource_usage *from, const resource_usage *to)
    {
        command_list_data *data = is_d3d12(cmd_list) ? cmd_list->get_private_data<command_list_data>() : nullptr;
        if (data == nullptr)
            return;
        depths.barrier(data->depth, count, resources, to);
        frame_trace.barrier(cmd_list, count, resources, from, to);
    }

    void on_init_resource(device *device, const resource_desc &desc, const subresource_data *, resource_usage state, resource resource)
    {
        if (device->get_api() == device_api::d3d12)
            depths.created(resource, desc, state);
    }

    void on_destroy_resource(device *device, resource resource)
    {
        if (device->get_api() == device_api::d3d12)
            depths.destroyed(resource);
    }

    bool on_clear_depth(command_list *cmd_list, resource_view dsv, const float *depth, const uint8_t *, uint32_t, const rect *)
    {
        if (frame_trace.on() && is_d3d12(cmd_list) && dsv != 0 && depth != nullptr)
            frame_trace.depth(cmd_list, cmd_list->get_device()->get_resource_from_view(dsv), true);
        return false;
    }

    bool on_draw_indirect(command_list *cmd_list, indirect_command, resource, uint64_t, uint32_t count, uint32_t)
    {
        if (command_list_data *data = is_d3d12(cmd_list) ? cmd_list->get_private_data<command_list_data>() : nullptr)
            data->depth.draw(count);
        if (frame_trace.on() && is_d3d12(cmd_list))
            frame_trace.count(cmd_list, count);
        return false;
    }

    void on_execute(command_queue *, command_list *cmd_list)
    {
        if (is_d3d12(cmd_list))
        {
            if (const command_list_data *data = cmd_list->get_private_data<command_list_data>())
                depths.executed(data->depth);
            frame_trace.depth(cmd_list, { 0 });
            frame_trace.execute(cmd_list);
        }
    }

    // Set while effects run at a marker, for the first of them: the scene's depth buffer, in the state ReShade names.
    thread_local resource marker_depth = { 0 };
    uint32_t depth_copies = 0;

    resource_usage named_state(const resource_desc &desc) { return desc.usage & (resource_usage::depth_stencil | resource_usage::shader_resource); }

    // Copies this frame's depth over the one ReShade gives effects, once ReShade has chosen its texture.
    void copy_depth(effect_runtime *runtime, command_list *cmd_list)
    {
        const resource depth = std::exchange(marker_depth, { 0 });
        const effect_texture_variable variable = depth != 0 ? runtime->find_texture_variable(nullptr, "DepthBufferTex") : effect_texture_variable { 0 };
        resource_view srv = { 0 }, srgb = { 0 };
        if (variable != 0)
            runtime->get_texture_binding(variable, &srv, &srgb);
        if (srv == 0)
            return;
        device *device = runtime->get_device();
        const resource copy = device->get_resource_from_view(srv);
        const resource_desc from = device->get_resource_desc(depth), to = device->get_resource_desc(copy);
        if (copy == depth || from.texture.width != to.texture.width || from.texture.height != to.texture.height || format_to_typeless(from.texture.format) != format_to_typeless(to.texture.format))
            return;
        const resource resources[] = { depth, copy };
        const resource_usage named = named_state(from);
        const resource_usage before[] = { named, resource_usage::shader_resource }, during[] = { resource_usage::copy_source, resource_usage::copy_dest };
        cmd_list->barrier(2, resources, before, during);
        cmd_list->copy_resource(depth, copy);
        cmd_list->barrier(2, resources, during, before);
        ++depth_copies;
    }

    void on_begin_effects(effect_runtime *runtime, command_list *cmd_list, resource_view, resource_view)
    {
        if (marker_depth != 0)
            copy_depth(runtime, cmd_list);
        frame_trace.effects(runtime);
    }

    // State of a Direct3D 12 command list, or null.
    command_state *state_of(command_list *cmd_list)
    {
        command_list_data *data = is_d3d12(cmd_list) ? cmd_list->get_private_data<command_list_data>() : nullptr;
        return data != nullptr ? &data->state : nullptr;
    }

    void on_bind_pipeline(command_list *cmd_list, pipeline_stage, pipeline pipeline)
    {
        if (command_state *state = state_of(cmd_list))
            state->pipeline = pipeline;
    }

    void on_bind_pipeline_states(command_list *cmd_list, uint32_t count, const dynamic_state *states, const uint32_t *values)
    {
        if (command_state *state = state_of(cmd_list))
            state->set_dynamic(count, states, values);
    }

    void on_bind_viewports(command_list *cmd_list, uint32_t first, uint32_t count, const viewport *viewports)
    {
        if (command_state *state = state_of(cmd_list))
            command_state::set_range(state->viewports, first, count, viewports);
    }

    void on_bind_scissors(command_list *cmd_list, uint32_t first, uint32_t count, const rect *rects)
    {
        if (command_state *state = state_of(cmd_list))
            command_state::set_range(state->scissors, first, count, rects);
    }

    void on_push_constants(command_list *cmd_list, shader_stage stages, pipeline_layout layout, uint32_t param, uint32_t first, uint32_t count, const void *values)
    {
        if (command_state *state = state_of(cmd_list))
            state->push_constants(stages, layout, param, first, count, values);
    }

    void on_bind_tables(command_list *cmd_list, shader_stage stages, pipeline_layout layout, uint32_t first, uint32_t count, const descriptor_table *tables, uint32_t, const uint32_t *)
    {
        if (command_state *state = state_of(cmd_list))
            state->bind_tables(stages, layout, first, count, tables);
    }

    void on_bind_vertices(command_list *cmd_list, uint32_t first, uint32_t count, const resource *buffers, const uint64_t *offsets, const uint32_t *strides)
    {
        if (command_state *state = state_of(cmd_list))
            state->bind_vertices(first, count, buffers, offsets, strides);
    }

    void on_push_descriptors(command_list *cmd_list, shader_stage stages, pipeline_layout layout, uint32_t param, const descriptor_table_update &update)
    {
        if (command_state *state = state_of(cmd_list))
        {
            state->push_descriptors(stages, layout, param, update);
            return;
        }
        if ((stages & shader_stage::pixel) == 0 ||
            (update.type != descriptor_type::shader_resource_view && update.type != descriptor_type::buffer_shader_resource_view))
            return;
        command_list_data *data = cmd_list->get_private_data<command_list_data>();
        if (data == nullptr)
            return;
        const auto views = static_cast<const resource_view *>(update.descriptors);
        const std::shared_lock<std::shared_mutex> lock(views_mutex);
        for (uint32_t i = 0; i < update.count && update.binding + i < 32; ++i)
        {
            const uint32_t bit = 1u << (update.binding + i);
            if (views[i] != 0 && marker_views.count(views[i].handle) != 0)
                data->marker_slots |= bit;
            else
                data->marker_slots &= ~bit;
        }
    }

    bool is_back_buffer(effect_runtime *runtime, resource target)
    {
        // Direct3D 12 has one for each frame under way.
        for (uint32_t i = 0; i < runtime->get_back_buffer_count(); ++i)
        {
            if (runtime->get_back_buffer(i) == target)
                return true;
        }
        return false;
    }

    // Vertices the CPU can read, or 0 bytes.
    uint32_t read_vertices(device *device, const command_state &state, uint32_t first, uint32_t count, uint8_t (&bytes)[MostVertices * MostStride])
    {
        if (state.vertices.empty() || state.vertices[0].buffer == 0 || state.vertices[0].stride < 4 || state.vertices[0].stride > MostStride || count > MostVertices)
            return 0;
        const command_state::vertex_buffer &vertices = state.vertices[0];
        const resource_desc desc = device->get_resource_desc(vertices.buffer);
        const uint64_t offset = vertices.offset + static_cast<uint64_t>(first) * vertices.stride;
        const uint32_t size = count * vertices.stride;
        void *data = nullptr;
        if (desc.heap == memory_heap::default_ || offset + size > desc.buffer.size || !device->map_buffer_region(vertices.buffer, offset, size, map_access::read_only, &data))
            return 0;
        std::memcpy(bytes, data, size);
        device->unmap_buffer_region(vertices.buffer);
        return size;
    }

    // Every vertex is in the middle of the screen, and has the marker's color, at the same place in its bytes. The aura's specks,
    // and a white aura's haze, have the color too as they fade, with positions in the world.
    bool is_marker(const uint8_t *bytes, uint32_t size, uint32_t stride)
    {
        if (stride < 8)
            return false;
        for (uint32_t vertex = 0; vertex < size; vertex += stride)
        {
            float position[2];
            std::memcpy(position, bytes + vertex, sizeof(position));
            // Not a number is no marker either.
            if (!(std::fabs(position[0] - 0.5f) < MarkerReach && std::fabs(position[1] - 0.5f) < MarkerReach))
                return false;
        }
        for (uint32_t at = 0; size != 0 && at + 4 <= stride; at += 4)
        {
            uint32_t same = 0;
            for (uint32_t vertex = 0; vertex < size; vertex += stride)
            {
                uint32_t color;
                std::memcpy(&color, bytes + vertex + at, 4);
                same += color == MarkerColor ? 1 : 0;
            }
            if (same * stride == size)
                return true;
        }
        return false;
    }

    void count_marker()
    {
        if (shared_data *data = shared.load())
            InterlockedIncrement(&data->count);
    }

    void draw_d3d11(command_list *cmd_list, command_list_data &data, effect_runtime *runtime, LONG mode)
    {
        if (data.marker_slots == 0)
            return;
        device *device = cmd_list->get_device();
        const resource target = device->get_resource_from_view(data.target);
        if (!is_back_buffer(runtime, target))
        {
            report_target(device->get_resource_desc(target), "not the back buffer");
            return;
        }
        found = true;
        count_marker();
        if (mode == mode_run)
        {
            report_target(device->get_resource_desc(target), "effects run");
            // ReShade puts the command list's state back.
            const resource_view view = data.target;
            runtime->render_effects(cmd_list, view, view);
        }
    }

    thread_local uint32_t techniques_drawn = 0;
    uint32_t incomplete = 0;

    void on_render_technique(effect_runtime *, effect_technique, command_list *, resource_view, resource_view) { ++techniques_drawn; }

    // Enabled effects on a frame that isn't shown yet, in their order. ReShade's render_effects only runs once between two
    // frames shown.
    void render_ahead(effect_runtime *runtime, command_list *cmd_list, resource_view target, const depth_tracker::list_use &use)
    {
        std::unique_lock<std::timed_mutex> lock(runtime_mutex, MostWait);
        if (!runtime->get_effects_state())
            return;
        std::vector<effect_technique> techniques;
        runtime->enumerate_techniques(nullptr, [&techniques](effect_runtime *owner, effect_technique technique) {
            if (owner->get_technique_state(technique))
                techniques.push_back(technique);
        });
        techniques_drawn = 0;
        resource_usage state = resource_usage::undefined;
        const resource depth = depths.at_marker(use, state);
        const resource_usage named = depth != 0 ? named_state(runtime->get_device()->get_resource_desc(depth)) : resource_usage::undefined;
        if (depth != 0)
            cmd_list->barrier(depth, state, named);
        marker_depth = depth;
        for (const effect_technique technique : techniques)
            runtime->render_technique(technique, cmd_list, target, target);
        if (depth != 0)
            cmd_list->barrier(depth, named, state);
        marker_depth = { 0 };
        // There are none while ReShade compiles effects.
        if ((lock.owns_lock() && techniques_drawn == techniques.size()) || techniques.empty())
            return;
        // More than one reason can apply.
        char text[160];
        std::snprintf(text, sizeof(text), "Effects incomplete at a marker: %u of %zu drawn, %s, target is %s back buffer.", techniques_drawn, techniques.size(),
            lock.owns_lock() ? "locked" : "not locked", runtime->get_current_back_buffer() == cmd_list->get_device()->get_resource_from_view(target) ? "the current" : "a later");
        const std::lock_guard<std::mutex> log_lock(log_mutex);
        if (++incomplete <= 20)
            log(text);
    }

    void draw_d3d12(command_list *cmd_list, command_list_data &data, effect_runtime *runtime, LONG mode, uint32_t first, uint32_t count)
    {
        device *device = cmd_list->get_device();
        const bool back_buffer = is_back_buffer(runtime, data.target_resource);
        const bool traced = frame_trace.on() && back_buffer;
        if (frame_trace.on())
            frame_trace.count(cmd_list, count);
        if ((!back_buffer && !traced) || count < 3)
            return;
        uint8_t bytes[MostVertices * MostStride];
        const uint32_t size = read_vertices(device, data.state, first, std::min(count, MostVertices), bytes);
        const bool marker = count <= MostVertices && is_marker(bytes, size, size != 0 ? data.state.vertices[0].stride : 0);
        if (traced)
            frame_trace.draw(cmd_list, data.state, data.target_resource, back_buffer, first, count, bytes, size, marker);
        if (!marker || mode == mode_off)
            return;
        const resource_desc desc = device->get_resource_desc(data.target_resource);
        if (!back_buffer)
        {
            report_target(desc, "not the back buffer");
            return;
        }
        if (data.state.in_pass && !data.state.can_split())
        {
            report_target(desc, "in a render pass that can't be split");
            return;
        }
        {
            const std::lock_guard<std::mutex> lock(marked_mutex);
            if (!marked.insert(data.target_resource.handle).second)
                return;
        }
        data.depth.has_marker = true;
        count_marker();
        if (mode == mode_run)
        {
            const bool in_pass = data.state.in_pass;
            report_target(desc, in_pass ? "effects run, in a render pass" : "effects run");
            if (in_pass)
                cmd_list->end_render_pass();
            render_ahead(runtime, cmd_list, data.target, data.depth);
            data.state.restore(cmd_list);
            if (in_pass)
                data.state.resume_pass(cmd_list);
        }
    }

    void on_any_draw(command_list *cmd_list, uint32_t first, uint32_t count)
    {
        command_list_data *data = cmd_list->get_private_data<command_list_data>();
        const LONG mode = marker_mode();
        effect_runtime *runtime = main_runtime.load();
        if (data != nullptr && is_d3d12(cmd_list))
            data->depth.draw(count);
        if (data != nullptr && data->target == 0 && frame_trace.on() && is_d3d12(cmd_list))
            frame_trace.count(cmd_list, count);
        if (data == nullptr || data->target == 0 || runtime == nullptr || (mode == mode_off && !frame_trace.on()))
            return;
        if (is_d3d12(cmd_list))
            draw_d3d12(cmd_list, *data, runtime, mode, first, count);
        else if (mode != mode_off && !found.load())
            draw_d3d11(cmd_list, *data, runtime, mode);
    }

    bool on_draw(command_list *cmd_list, uint32_t vertices, uint32_t, uint32_t first, uint32_t)
    {
        on_any_draw(cmd_list, first, vertices);
        return false;
    }

    // Vertices from the first one used; a sprite's indices start at it.
    bool on_draw_indexed(command_list *cmd_list, uint32_t indices, uint32_t, uint32_t, int32_t offset, uint32_t)
    {
        on_any_draw(cmd_list, static_cast<uint32_t>(std::max(offset, 0)), indices == 6 ? 4 : indices);
        return false;
    }

    // Before ReShade's own part of a present.
    void on_present(command_queue *, swapchain *chain, const rect *, const rect *, uint32_t, const rect *)
    {
        effect_runtime *runtime = main_runtime.load();
        if (runtime == nullptr || chain->get_device()->get_api() != device_api::d3d12 || presenting)
            return;
        presenting = runtime_mutex.try_lock_for(MostWait);
        {
            const std::lock_guard<std::mutex> lock(marked_mutex);
            shown_marked = marked.erase(chain->get_current_back_buffer().handle) != 0;
        }
        // With no target, updates effects' variables, and ReShade doesn't run effects on this frame again.
        if (shown_marked && marker_mode() == mode_run)
            runtime->render_effects(runtime->get_command_queue()->get_immediate_command_list(), { 0 }, { 0 });
    }

    void end_present()
    {
        if (presenting)
            runtime_mutex.unlock();
        presenting = false;
    }

    void on_finish_present(command_queue *, swapchain *chain)
    {
        if (chain->get_device()->get_api() == device_api::d3d12)
            end_present();
    }

    void on_reshade_present(effect_runtime *runtime)
    {
        if (runtime != main_runtime.load())
            return;
        const bool d3d12 = runtime->get_device()->get_api() == device_api::d3d12;
        const bool found_now = d3d12 ? shown_marked : found.exchange(false);
        shared_data *data = shared.load();
        if (d3d12)
        {
            uint32_t width = 0, height = 0;
            runtime->get_screenshot_width_and_height(&width, &height);
            depths.present(runtime->get_device(), width, height);
            end_present();
        }
        // A whole frame, from one present to the next, once ReShade's own effects are drawn.
        frame_trace.present(runtime, found_now);
        if (data != nullptr && data->traces != traces_done)
        {
            traces_done = data->traces;
            frame_trace.start();
        }
        if (marker_mode() != mode_run)
        {
            frames = frames_found = 0;
            return;
        }
        frames++;
        frames_found += found_now ? 1 : 0;
        if (frames == ReportFrames)
        {
            if (frames_found != last_frames_found)
            {
                char text[96];
                std::snprintf(text, sizeof(text), "Marker in %u of %u frames, depth copied in %u.", frames_found, frames, depth_copies);
                log(text);
                last_frames_found = frames_found;
            }
            frames = frames_found = depth_copies = 0;
        }
    }
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID)
{
    using reshade::addon_event;
    switch (reason)
    {
    case DLL_PROCESS_ATTACH:
        if (!reshade::register_addon(module))
            return FALSE;
        open_shared();
        reshade::register_event<addon_event::init_effect_runtime>(on_init_effect_runtime);
        reshade::register_event<addon_event::destroy_effect_runtime>(on_destroy_effect_runtime);
        reshade::register_event<addon_event::init_command_list>(on_init_command_list);
        reshade::register_event<addon_event::destroy_command_list>(on_destroy_command_list);
        reshade::register_event<addon_event::reset_command_list>(on_reset_command_list);
        reshade::register_event<addon_event::init_resource_view>(on_init_resource_view);
        reshade::register_event<addon_event::destroy_resource_view>(on_destroy_resource_view);
        reshade::register_event<addon_event::bind_render_targets_and_depth_stencil>(on_bind_targets);
        reshade::register_event<addon_event::init_resource>(on_init_resource);
        reshade::register_event<addon_event::destroy_resource>(on_destroy_resource);
        reshade::register_event<addon_event::barrier>(on_barrier);
        reshade::register_event<addon_event::clear_depth_stencil_view>(on_clear_depth);
        reshade::register_event<addon_event::draw_or_dispatch_indirect>(on_draw_indirect);
        reshade::register_event<addon_event::execute_command_list>(on_execute);
        reshade::register_event<addon_event::reshade_begin_effects>(on_begin_effects);
        reshade::register_event<addon_event::reshade_render_technique>(on_render_technique);
        reshade::register_event<addon_event::begin_render_pass>(on_begin_pass);
        reshade::register_event<addon_event::end_render_pass>(on_end_pass);
        reshade::register_event<addon_event::bind_pipeline>(on_bind_pipeline);
        reshade::register_event<addon_event::bind_pipeline_states>(on_bind_pipeline_states);
        reshade::register_event<addon_event::bind_viewports>(on_bind_viewports);
        reshade::register_event<addon_event::bind_scissor_rects>(on_bind_scissors);
        reshade::register_event<addon_event::push_constants>(on_push_constants);
        reshade::register_event<addon_event::push_descriptors>(on_push_descriptors);
        reshade::register_event<addon_event::bind_descriptor_tables>(on_bind_tables);
        reshade::register_event<addon_event::bind_vertex_buffers>(on_bind_vertices);
        reshade::register_event<addon_event::draw>(on_draw);
        reshade::register_event<addon_event::draw_indexed>(on_draw_indexed);
        reshade::register_event<addon_event::present>(on_present);
        reshade::register_event<addon_event::finish_present>(on_finish_present);
        reshade::register_event<addon_event::reshade_present>(on_reshade_present);
        break;
    case DLL_PROCESS_DETACH:
        reshade::unregister_addon(module);
        close_shared();
        break;
    }
    return TRUE;
}
