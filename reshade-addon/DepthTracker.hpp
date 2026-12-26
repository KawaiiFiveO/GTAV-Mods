// Direct3D 12: the scene's depth buffer and the state the game leaves it in, for a copy at the marker. ReShade copies depth once
// between two frames shown, and names a state that the game's buffer isn't in there.

#pragma once

#include <reshade.hpp>

#include <cmath>
#include <map>
#include <mutex>
#include <shared_mutex>
#include <unordered_map>
#include <unordered_set>

class depth_tracker
{
    using resource = reshade::api::resource;
    using usage = reshade::api::resource_usage;

public:
    // One command list's use of depth buffers.
    struct list_use
    {
        struct entry { uint64_t vertices = 0; usage state = usage::undefined; };
        std::map<uint64_t, entry> buffers;
        uint64_t bound = 0;
        bool has_marker = false;

        void draw(uint64_t vertices) { if (bound != 0) buffers[bound].vertices += vertices; }
    };

    void created(resource resource, const reshade::api::resource_desc &desc, usage state)
    {
        if (desc.type != reshade::api::resource_type::texture_2d || (desc.usage & usage::depth_stencil) == 0)
            return;
        const std::unique_lock<std::shared_mutex> lock(known_mutex);
        known.insert(resource.handle);
        const std::lock_guard<std::mutex> buffers_lock(mutex);
        buffers[resource.handle] = { 0, state };
    }

    void destroyed(resource resource)
    {
        {
            const std::unique_lock<std::shared_mutex> lock(known_mutex);
            if (known.erase(resource.handle) == 0)
                return;
        }
        const std::lock_guard<std::mutex> lock(mutex);
        buffers.erase(resource.handle);
        if (main == resource.handle)
            main = 0;
    }

    void barrier(list_use &use, uint32_t count, const resource *resources, const usage *to)
    {
        const std::shared_lock<std::shared_mutex> lock(known_mutex);
        for (uint32_t i = 0; i < count; ++i)
        {
            if (resources[i] != 0 && known.count(resources[i].handle) != 0)
                use.buffers[resources[i].handle].state = to[i];
        }
    }

    // In the order the GPU gets lists.
    void executed(const list_use &use)
    {
        const std::lock_guard<std::mutex> lock(mutex);
        if (use.has_marker && main != 0)
            marker_state = buffers[main].state;
        for (const auto &[handle, entry] : use.buffers)
        {
            buffer &all = buffers[handle];
            all.vertices += entry.vertices;
            if (entry.state != usage::undefined)
                all.state = entry.state;
        }
    }

    // At the end of a frame: the buffer with the most drawn in it, of the screen's shape.
    void present(reshade::api::device *device, uint32_t width, uint32_t height)
    {
        const std::lock_guard<std::mutex> lock(mutex);
        uint64_t most = 0, chosen = 0;
        for (auto &[handle, entry] : buffers)
        {
            if (entry.vertices > most)
            {
                const reshade::api::resource_desc desc = device->get_resource_desc({ handle });
                const float shape = static_cast<float>(desc.texture.width) * height / (static_cast<float>(desc.texture.height) * width);
                if (desc.texture.samples == 1 && desc.texture.width * 3 >= width && std::fabs(shape - 1.0f) < 0.1f)
                {
                    most = entry.vertices;
                    chosen = handle;
                }
            }
            entry.vertices = 0;
        }
        if (chosen == 0)
            return;
        if (chosen != main)
            marker_state = usage::undefined;
        main = chosen;
    }

    // The scene's depth buffer, and its state at the marker of a list; 0 while it isn't known.
    resource at_marker(const list_use &use, usage &state)
    {
        const std::lock_guard<std::mutex> lock(mutex);
        const auto own = use.buffers.find(main);
        state = own != use.buffers.end() && own->second.state != usage::undefined ? own->second.state : marker_state;
        return { main != 0 && state != usage::undefined ? main : 0 };
    }

private:
    struct buffer { uint64_t vertices = 0; usage state = usage::undefined; };
    std::shared_mutex known_mutex;
    std::unordered_set<uint64_t> known;
    std::mutex mutex;
    std::unordered_map<uint64_t, buffer> buffers;
    uint64_t main = 0;
    usage marker_state = usage::undefined;
};
