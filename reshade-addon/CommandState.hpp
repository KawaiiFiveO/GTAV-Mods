// Graphics state of a Direct3D 12 command list, recorded from ReShade's events. ReShade puts state back after its effects on
// Direct3D 11, but not on 12.

#pragma once

#include <d3d12.h>
#include <reshade.hpp>

#include <algorithm>
#include <map>
#include <utility>
#include <vector>

struct command_state
{
    // Value of one root parameter.
    struct root_value
    {
        enum { table, constants, cbv, srv, uav } type = table;
        // Table's handle, or a buffer's GPU address.
        uint64_t handle = 0;
        std::vector<uint32_t> values;
    };
    struct root_state
    {
        reshade::api::pipeline_layout layout = { 0 };
        std::map<uint32_t, root_value> params;
    };
    struct vertex_buffer
    {
        reshade::api::resource buffer = { 0 };
        uint64_t offset = 0;
        uint32_t stride = 0;
    };

    reshade::api::pipeline pipeline = { 0 };
    // Graphics, then compute.
    root_state roots[2];
    std::vector<reshade::api::resource_view> targets;
    reshade::api::resource_view depth = { 0 };
    std::vector<reshade::api::viewport> viewports;
    std::vector<reshade::api::rect> scissors;
    reshade::api::primitive_topology topology = reshade::api::primitive_topology::undefined;
    uint32_t stencil = 0;
    // For the marker's vertices; effects leave them bound.
    std::vector<vertex_buffer> vertices;

    bool in_pass = false;
    std::vector<reshade::api::render_pass_render_target_desc> pass_targets;
    reshade::api::render_pass_depth_stencil_desc pass_depth;
    bool pass_has_depth = false;
    reshade::api::render_pass_flags pass_flags = reshade::api::render_pass_flags::none;

    static bool is_graphics(reshade::api::shader_stage stages) { return (stages & reshade::api::shader_stage::all_graphics) != 0; }
    static bool is_compute(reshade::api::shader_stage stages) { return (stages & reshade::api::shader_stage::all_compute) != 0; }

    // A new root signature drops every root value; the same one set again keeps them, as in Direct3D 12.
    template <typename F>
    void each_root(reshade::api::shader_stage stages, reshade::api::pipeline_layout layout, F set)
    {
        for (int i = 0; i < 2; ++i)
        {
            if (!(i == 0 ? is_graphics(stages) : is_compute(stages)))
                continue;
            if (roots[i].layout != layout)
                roots[i] = { layout, {} };
            set(roots[i]);
        }
    }

    void bind_tables(reshade::api::shader_stage stages, reshade::api::pipeline_layout layout, uint32_t first, uint32_t count, const reshade::api::descriptor_table *tables)
    {
        each_root(stages, layout, [&](root_state &root) {
            for (uint32_t i = 0; i < count; ++i)
                root.params[first + i] = { root_value::table, tables[i].handle, {} };
        });
    }

    void push_constants(reshade::api::shader_stage stages, reshade::api::pipeline_layout layout, uint32_t param, uint32_t first, uint32_t count, const void *values)
    {
        each_root(stages, layout, [&](root_state &root) {
            root_value &value = root.params[param];
            value.type = root_value::constants;
            if (value.values.size() < first + count)
                value.values.resize(first + count);
            std::copy_n(static_cast<const uint32_t *>(values), count, value.values.begin() + first);
        });
    }

    void set_dynamic(uint32_t count, const reshade::api::dynamic_state *states, const uint32_t *values)
    {
        for (uint32_t i = 0; i < count; ++i)
        {
            if (states[i] == reshade::api::dynamic_state::primitive_topology)
                topology = static_cast<reshade::api::primitive_topology>(values[i]);
            else if (states[i] == reshade::api::dynamic_state::front_stencil_reference_value)
                stencil = values[i];
        }
    }

    template <typename T>
    static void set_range(std::vector<T> &all, uint32_t first, uint32_t count, const T *values)
    {
        if (all.size() < first + count)
            all.resize(first + count);
        std::copy_n(values, count, all.begin() + first);
    }

    void bind_vertices(uint32_t first, uint32_t count, const reshade::api::resource *buffers, const uint64_t *offsets, const uint32_t *strides)
    {
        if (vertices.size() < first + count)
            vertices.resize(first + count);
        for (uint32_t i = 0; i < count; ++i)
            vertices[first + i] = { buffers[i], offsets[i], strides[i] };
    }

    // Buffers set by address, without a table.
    void push_descriptors(reshade::api::shader_stage stages, reshade::api::pipeline_layout layout, uint32_t param, const reshade::api::descriptor_table_update &update)
    {
        using reshade::api::descriptor_type;
        root_value value;
        switch (update.type)
        {
        case descriptor_type::constant_buffer:
        {
            const auto &range = *static_cast<const reshade::api::buffer_range *>(update.descriptors);
            value.type = root_value::cbv;
            value.handle = range.buffer != 0 ? reinterpret_cast<ID3D12Resource *>(range.buffer.handle)->GetGPUVirtualAddress() + range.offset : 0;
            break;
        }
        case descriptor_type::buffer_shader_resource_view:
        case descriptor_type::acceleration_structure:
            value.type = root_value::srv;
            value.handle = *static_cast<const uint64_t *>(update.descriptors);
            break;
        case descriptor_type::buffer_unordered_access_view:
            value.type = root_value::uav;
            value.handle = *static_cast<const uint64_t *>(update.descriptors);
            break;
        default:
            return;
        }
        each_root(stages, layout, [&](root_state &root) { root.params[param] = value; });
    }

    void begin_pass(uint32_t count, const reshade::api::render_pass_render_target_desc *rts, const reshade::api::render_pass_depth_stencil_desc *ds, reshade::api::render_pass_flags flags)
    {
        in_pass = true;
        pass_targets.assign(rts, rts + count);
        pass_has_depth = ds != nullptr;
        if (ds != nullptr)
            pass_depth = *ds;
        pass_flags = flags;
    }

    // The pass can be ended early and begun again.
    bool can_split() const { return pass_flags == reshade::api::render_pass_flags::none; }

    void resume_pass(reshade::api::command_list *cmd_list) const
    {
        using namespace reshade::api;
        std::vector<render_pass_render_target_desc> rts = pass_targets;
        for (render_pass_render_target_desc &rt : rts)
            rt.load_op = render_pass_load_op::load;
        render_pass_depth_stencil_desc ds = pass_depth;
        if (ds.depth_load_op != render_pass_load_op::no_access)
            ds.depth_load_op = render_pass_load_op::load;
        if (ds.stencil_load_op != render_pass_load_op::no_access)
            ds.stencil_load_op = render_pass_load_op::load;
        cmd_list->begin_render_pass(static_cast<uint32_t>(rts.size()), rts.data(), pass_has_depth ? &ds : nullptr);
    }

    // Puts everything back but a render pass.
    void restore(reshade::api::command_list *cmd_list) const
    {
        using namespace reshade::api;
        const auto native = reinterpret_cast<ID3D12GraphicsCommandList *>(cmd_list->get_native());
        for (int i = 0; i < 2; ++i)
        {
            if (roots[i].layout == 0)
                continue;
            const shader_stage stages = i == 0 ? shader_stage::all_graphics : shader_stage::all_compute;
            // With no tables, sets the game's descriptor heaps and the root signature.
            cmd_list->bind_descriptor_tables(stages, roots[i].layout, 0, 0, nullptr);
            // Tables first, as a change of heaps drops them.
            for (const auto &[param, value] : roots[i].params)
            {
                const descriptor_table table = { value.handle };
                if (value.type == root_value::table && table != 0)
                    cmd_list->bind_descriptor_tables(stages, roots[i].layout, param, 1, &table);
            }
            for (const auto &[param, value] : roots[i].params)
            {
                switch (value.type)
                {
                case root_value::constants:
                    cmd_list->push_constants(stages, roots[i].layout, param, 0, static_cast<uint32_t>(value.values.size()), value.values.data());
                    break;
                case root_value::cbv:
                    i == 0 ? native->SetGraphicsRootConstantBufferView(param, value.handle) : native->SetComputeRootConstantBufferView(param, value.handle);
                    break;
                case root_value::srv:
                    i == 0 ? native->SetGraphicsRootShaderResourceView(param, value.handle) : native->SetComputeRootShaderResourceView(param, value.handle);
                    break;
                case root_value::uav:
                    i == 0 ? native->SetGraphicsRootUnorderedAccessView(param, value.handle) : native->SetComputeRootUnorderedAccessView(param, value.handle);
                    break;
                default:
                    break;
                }
            }
        }
        if (pipeline != 0)
            cmd_list->bind_pipeline(pipeline_stage::all, pipeline);
        if (topology != primitive_topology::undefined)
            cmd_list->bind_pipeline_state(dynamic_state::primitive_topology, static_cast<uint32_t>(topology));
        native->OMSetStencilRef(stencil);
        if (!viewports.empty())
            cmd_list->bind_viewports(0, static_cast<uint32_t>(viewports.size()), viewports.data());
        if (!scissors.empty())
            cmd_list->bind_scissor_rects(0, static_cast<uint32_t>(scissors.size()), scissors.data());
        if (!in_pass && (!targets.empty() || depth != 0))
            cmd_list->bind_render_targets_and_depth_stencil(static_cast<uint32_t>(targets.size()), targets.data(), depth);
    }
};
