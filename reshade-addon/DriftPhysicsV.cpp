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
    // Shared memory from ReShadeMarker.cs: an int, 1 while the marker is drawn.
    constexpr char SharedName[] = "Local\\DriftPhysicsV.Marker";
    constexpr uint32_t ReportFrames = 1000;

    struct __declspec(uuid("5D1C7A52-0C0F-4B7B-9A53-6C0C4E0B7F11")) command_list_data
    {
        // Pixel shader texture slots with the marker's texture, a bit each, for the first 32.
        uint32_t marker_slots = 0;
        resource_view target = { 0 };
    };

    std::atomic<effect_runtime *> main_runtime = nullptr;
    std::atomic<bool> ran = false;

    std::shared_mutex views_mutex;
    std::unordered_set<uint64_t> marker_views;

    HANDLE shared_file = nullptr;
    std::atomic<const volatile LONG *> shared_flag = nullptr;

    // Frames ran in the last report starts at a count that can't occur.
    uint32_t frames = 0, frames_ran = 0, last_frames_ran = ReportFrames + 1;
    std::mutex log_mutex;
    std::string last_target;

    void log(const char *text)
    {
        reshade::log::message(reshade::log::level::info, text);
    }

    bool marker_on()
    {
        const volatile LONG *flag = shared_flag.load();
        return flag != nullptr && *flag != 0;
    }

    void open_shared()
    {
        if (shared_flag.load() != nullptr)
            return;
        if (shared_file == nullptr)
            shared_file = OpenFileMappingA(FILE_MAP_READ, FALSE, SharedName);
        if (shared_file != nullptr)
            shared_flag = static_cast<const volatile LONG *>(MapViewOfFile(shared_file, FILE_MAP_READ, 0, 0, sizeof(LONG)));
    }

    void close_shared()
    {
        if (const volatile LONG *flag = shared_flag.exchange(nullptr))
            UnmapViewOfFile(const_cast<const LONG *>(flag));
        if (shared_file != nullptr)
            CloseHandle(shared_file);
        shared_file = nullptr;
    }

    void report_target(const resource_desc &desc, bool back_buffer, bool immediate, const char *result)
    {
        char text[256];
        std::snprintf(text, sizeof(text), "Marker on %ux%u, format %u, %u sample(s), %s, %s: %s", desc.texture.width, desc.texture.height,
            static_cast<uint32_t>(desc.texture.format), desc.texture.samples, back_buffer ? "back buffer" : "other target",
            immediate ? "immediate" : "deferred", result);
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
    }

    void on_destroy_effect_runtime(effect_runtime *runtime)
    {
        effect_runtime *expected = runtime;
        main_runtime.compare_exchange_strong(expected, nullptr);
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
        if (data == nullptr || data->marker_slots == 0 || data->target == 0 || !marker_on() || ran.load())
            return;
        effect_runtime *runtime = main_runtime.load();
        if (runtime == nullptr)
            return;

        device *device = cmd_list->get_device();
        const resource target = device->get_resource_from_view(data->target);
        const resource_desc desc = device->get_resource_desc(target);
        const bool back_buffer = target == runtime->get_current_back_buffer();
        const bool immediate = cmd_list == runtime->get_command_queue()->get_immediate_command_list();
        uint32_t width = 0, height = 0;
        runtime->get_screenshot_width_and_height(&width, &height);
        if (desc.texture.samples > 1 || desc.texture.width != width || desc.texture.height != height)
        {
            report_target(desc, back_buffer, immediate, "target not supported");
            return;
        }

        ran = true;
        report_target(desc, back_buffer, immediate, "effects run");
        // The game's own view for both color spaces. ReShade puts the command list's state back.
        const resource_view view = data->target;
        runtime->render_effects(cmd_list, view, view);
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
        const bool ran_now = ran.exchange(false);
        open_shared();
        if (!marker_on())
        {
            frames = frames_ran = 0;
            return;
        }
        frames++;
        frames_ran += ran_now ? 1 : 0;
        if (frames == ReportFrames)
        {
            if (frames_ran != last_frames_ran)
            {
                char text[96];
                std::snprintf(text, sizeof(text), "Effects ran at the marker in %u of %u frames.", frames_ran, frames);
                log(text);
                last_frames_ran = frames_ran;
            }
            frames = frames_ran = 0;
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
