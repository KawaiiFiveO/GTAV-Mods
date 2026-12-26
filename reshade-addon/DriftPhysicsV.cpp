// ReShade add-on for Legacy, Direct3D 11: runs ReShade's effects where DriftPhysicsV draws its marker, before the HUD.
// Without a marker in a frame, ReShade runs them at the end of the frame.

#include <reshade.hpp>

#include <atomic>
#include <cstdio>
#include <mutex>
#include <shared_mutex>
#include <string>
#include <unordered_set>

using namespace reshade::api;

extern "C" __declspec(dllexport) const char *NAME = "DriftPhysicsV";
extern "C" __declspec(dllexport) const char *DESCRIPTION = "Runs effects before the HUD, where DriftPhysicsV draws its marker.";

namespace
{
    // The marker's texture, wrench in driftgauge.ytd. The gauge draws it too, after the marker.
    constexpr uint32_t MarkerSize = 48;
    // Shared memory with ReShadeMarker.cs, with the game's process ID after its name; ints: version while the add-on works in
    // this game, the script's mode, and the count of frames with a marker.
    constexpr char SharedName[] = "Local\\DriftPhysicsV.Marker.%lu";
    constexpr DWORD SharedBytes = 64;
    constexpr LONG SharedVersion = 1;
    enum mode : LONG { mode_off, mode_run, mode_watch };
    struct shared_data
    {
        volatile LONG version, mode, count;
    };
    constexpr uint32_t ReportFrames = 1000;

    struct __declspec(uuid("5D1C7A52-0C0F-4B7B-9A53-6C0C4E0B7F11")) command_list_data
    {
        // Pixel shader texture slots with the marker's texture, a bit each, for the first 32.
        uint32_t marker_slots = 0;
        resource_view target = { 0 };
    };

    std::atomic<effect_runtime *> main_runtime = nullptr;
    // A marker was found in this frame.
    std::atomic<bool> found = false;

    std::shared_mutex views_mutex;
    std::unordered_set<uint64_t> marker_views;

    HANDLE shared_file = nullptr;
    std::atomic<shared_data *> shared = nullptr;

    // Frames found in the last report starts at a count that can't occur.
    uint32_t frames = 0, frames_found = 0, last_frames_found = ReportFrames + 1;
    std::mutex log_mutex;
    std::string last_target;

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
        if (runtime->get_device()->get_api() != device_api::d3d11)
        {
            log("Only Direct3D 11 is supported; effects run at the end of the frame.");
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
        if (resource == 0 || view == 0 || (usage & resource_usage::shader_resource) == 0)
            return;
        const resource_desc desc = device->get_resource_desc(resource);
        if (desc.type != resource_type::texture_2d || desc.texture.width != MarkerSize || desc.texture.height != MarkerSize)
            return;
        const std::unique_lock<std::shared_mutex> lock(views_mutex);
        marker_views.insert(view.handle);
    }

    void on_destroy_resource_view(device *, resource_view view)
    {
        const std::unique_lock<std::shared_mutex> lock(views_mutex);
        marker_views.erase(view.handle);
    }

    void on_bind_targets(command_list *cmd_list, uint32_t count, const resource_view *rtvs, resource_view)
    {
        if (command_list_data *data = cmd_list->get_private_data<command_list_data>())
            data->target = count != 0 ? rtvs[0] : resource_view { 0 };
    }

    void on_push_descriptors(command_list *cmd_list, shader_stage stages, pipeline_layout, uint32_t, const descriptor_table_update &update)
    {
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

    void on_any_draw(command_list *cmd_list)
    {
        const command_list_data *data = cmd_list->get_private_data<command_list_data>();
        if (data == nullptr || data->marker_slots == 0 || data->target == 0 || found.load())
            return;
        const LONG mode = marker_mode();
        effect_runtime *runtime = main_runtime.load();
        if (mode == mode_off || runtime == nullptr)
            return;

        device *device = cmd_list->get_device();
        const resource target = device->get_resource_from_view(data->target);
        if (target != runtime->get_current_back_buffer())
        {
            report_target(device->get_resource_desc(target), "not the back buffer");
            return;
        }
        found = true;
        if (mode == mode_run)
        {
            report_target(device->get_resource_desc(target), "effects run");
            // ReShade puts the command list's state back.
            const resource_view view = data->target;
            runtime->render_effects(cmd_list, view, view);
        }
    }

    bool on_draw(command_list *cmd_list, uint32_t, uint32_t, uint32_t, uint32_t)
    {
        on_any_draw(cmd_list);
        return false;
    }

    bool on_draw_indexed(command_list *cmd_list, uint32_t, uint32_t, uint32_t, int32_t, uint32_t)
    {
        on_any_draw(cmd_list);
        return false;
    }

    void on_reshade_present(effect_runtime *runtime)
    {
        if (runtime != main_runtime.load())
            return;
        const bool found_now = found.exchange(false);
        shared_data *data = shared.load();
        if (data != nullptr && found_now)
            data->count = data->count + 1;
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
                std::snprintf(text, sizeof(text), "Marker in %u of %u frames.", frames_found, frames);
                log(text);
                last_frames_found = frames_found;
            }
            frames = frames_found = 0;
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
        reshade::register_event<addon_event::push_descriptors>(on_push_descriptors);
        reshade::register_event<addon_event::draw>(on_draw);
        reshade::register_event<addon_event::draw_indexed>(on_draw_indexed);
        reshade::register_event<addon_event::reshade_present>(on_reshade_present);
        break;
    case DLL_PROCESS_DETACH:
        reshade::unregister_addon(module);
        close_shared();
        break;
    }
    return TRUE;
}
