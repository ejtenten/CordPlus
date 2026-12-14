#pragma once

#define CP_IMAGE_BACKGROUND

static bool setImageBackground(bool enabled);

namespace builtins {
    struct Plugin_image_background : Defaults {
        static constexpr Panel panel = Panel::Images;

        static bool start() { return setImageBackground(true); }

        static void stop() { setImageBackground(false); }
    };
} // namespace builtins
