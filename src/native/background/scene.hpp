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
    Byte prefix[0x6c8];
    const PanelQuad* quads;
    Word count;
};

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
        constexpr auto tag = settingsMarker();
        bool workspace = false, controls = false;
        for (Word i = 0; i < scene.count; ++i) {
            const auto& q = scene.quads[i];
            if (!q.fill && q.color.a <= tag.a && q.color.h == tag.h && q.color.s == tag.s && q.color.l == tag.l)
                return i;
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
};
