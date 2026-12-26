#pragma once

#include "../gpui/widgets.hpp"

// Exact binary fractions survive GPUI's solid fill conversion. Alpha is below
// one 8-bit color step. This marks a paint boundary, never global visibility.
static constexpr Hsla settingsMarker() {
    return {0.6328125f, 0.2890625f, 0.453125f, 1.f / 1024};
}

// Read-only view of the submitted GPUI scene, borrowed for one render only.
struct PanelQuad {
    unsigned order, borderStyle;
    float x, y, width, height, mask[4];
    unsigned fill, colorSpace;
    Hsla color;
    float angle;
    struct Stop {
        Hsla color;
        float position;
    } stops[2];
    unsigned layer;
    Hsla border;
    float radii[4], widths[4];
};
static_assert(sizeof(PanelQuad) == 160);

struct BackgroundSceneView {
#ifdef CP_101989
    Byte prefix[0x6b0]; // 160-byte panel records. 0x6c8 now holds a different primitive.
#else
    Byte prefix[0x6c8];
#endif
    const PanelQuad* quads;
    Word count;
};

// Tail of the local control view. Only the helper writes target. The renderer
// publishes window-space edges, never scene pointers, text or screen contents.
struct PreviewMetrics {
    Word target, revision, window;
    unsigned width, height;
    float servers, chat, members, top, header;
    unsigned closed; // Last editor request cancelled by the settings frame or the renderer.
};
static_assert(sizeof(PreviewMetrics) == 56);

static bool isSettingsMarker(const PanelQuad& q) {
    constexpr auto tag = settingsMarker();
    return !q.fill && q.color.a <= tag.a && q.color.h == tag.h && q.color.s == tag.s && q.color.l == tag.l;
}

// A dimmer alone can belong to any popup. Check the actual UserSettings
// marker, even when a different overlay started earlier in paint order.
inline void checkEditorFrame(const BackgroundSceneView& scene, volatile PreviewMetrics& preview,
                             unsigned request) {
    for (Word i = 0; i < scene.count; ++i)
        if (isSettingsMarker(scene.quads[i])) return;
    preview.closed = request;
}

struct WindowSize {
    unsigned width, height;

    bool panel(const PanelQuad& q) const {
        // A theme can stack several two-stop gradients with transparent
        // ends. The solid color field is unused for these quads.
        if (q.fill > 1 || q.width < 32 || !height) return false;
        // Require a column reaching both ends of the workspace. A banner,
        // composer or toolbar can be just as wide as the chat. Use scene
        // bounds, never the dirty rect or the dimensions of a render tile.
        const float top = height * .16f, bottom = height * .84f;
        if (q.y > top || q.y + q.height < bottom) return false;
        // GPUI can clip a large fill to a small control. Its content mask
        // belongs to the scene and is independent of the dirty tile.
        if (q.mask[3] > 0 && (q.mask[1] > top || q.mask[1] + q.mask[3] < bottom)) return false;
        bool root = q.width >= width - 2.f && q.height >= height - 2.f;
        if (!root && q.radii[0] && q.radii[1] && q.radii[2] && q.radii[3]) return false;
        // Leave full-window translucent scrims above the content alone.
        if (!q.fill && (q.color.a <= 0 || (q.color.a < .96f && q.width >= width - 2.f))) return false;
        return true;
    }

    // Work in the scene's original draw order, not the current tile's batch.
    // A settings page can be as large as the entire workspace. Likewise an
    // inset modal can contain tall, square-edged panels of its own.
    Word firstOverlay(const BackgroundSceneView& scene) const {
        bool workspace = false, controls = false;
        for (Word i = 0; i < scene.count; ++i) {
            const auto& q = scene.quads[i];
            if (isSettingsMarker(q)) return i;
            if (!q.fill && q.color.a <= 0) continue;
            bool full = q.x <= 2 && q.x + q.width >= width - 2.f &&
                        q.y <= height * .1f && q.y + q.height >= height - 2.f &&
                        (!q.mask[2] || q.mask[2] >= width - 2.f) &&
                        (!q.mask[3] || q.mask[3] >= height * .9f);
            // A full-size dimmer starts a modal stack. An opaque screen
            // painted over existing controls is also a foreground surface.
            if (workspace && full && (controls || (!q.fill && q.color.a < .96f))) return i;
            if (panel(q)) workspace = true;
            else if (workspace && !full && q.width >= 8 && q.height >= 8) controls = true;
        }
        return scene.count;
    }

    bool measure(const BackgroundSceneView& scene, Word window, volatile PreviewMetrics& out) const {
        if (!width || !height) return false;
        Word end = firstOverlay(scene);
        float servers = float(width), chat = float(width), members = float(width), top = 0, header = 0;
        // A theme may only paint one side of a divider, or paint a full
        // gradient clipped to one column. Consider both visible edges.
        auto edge = [&](float x) {
            if (!(x >= 24 && x <= width - 32.f)) return;
            // Sort distinct column edges instead of assuming where a
            // resizable sidebar should end as a fraction of the window.
            if (x < servers - 8) {
                members = chat;
                chat = servers;
                servers = x;
            } else if (x > servers + 8 && x < chat - 8) {
                members = chat;
                chat = x;
            } else if (x > chat + 8 && x < members) members = x;
        };
        for (Word i = 0; i < end; ++i) {
            const auto& q = scene.quads[i];
            if (!panel(q)) continue;
            float l = q.x, r = l + q.width, y = q.y;
            if (q.mask[2] > 0) {
                if (l < q.mask[0]) l = q.mask[0];
                if (r > q.mask[0] + q.mask[2]) r = q.mask[0] + q.mask[2];
            }
            if (q.mask[3] > 0 && y < q.mask[1]) y = q.mask[1];
            if (r - l < 24) continue;
            edge(l);
            edge(r);
            if (y >= 8 && (!top || y < top)) top = y;
            if (y > header) header = y;
        }
        // A settings-only frame cannot replace a known workspace.
        if (servers > width * .2f || chat >= members) return false;
        if (out.window == window && out.width == width && out.height == height &&
            out.servers == servers && out.chat == chat && out.members == members &&
            out.top == top && out.header == header) return true;
        out.revision = out.revision + 1;
        out.window = window;
        out.width = width;
        out.height = height;
        out.servers = servers;
        out.chat = chat;
        out.members = members;
        out.top = top;
        out.header = header;
        out.revision = out.revision + 1;
        return true;
    }
};
