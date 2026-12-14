#define CP_IMAGE_ZOOM
extern "C" {
    extern Byte WheelZoom;
    const Byte* ViewerItem(const Byte*);
    bool ViewerObscured(const Byte*);
    float NativeZoomLimit(const Byte*, float, float, float);
}

namespace builtins {
    struct Plugin_image_zoom : Defaults {
        static bool start() {
            WheelZoom = 1;
            return true;
        }

        static void stop() { WheelZoom = 0; }
    };
} // namespace builtins

// The viewer already handles zoom around the pointer and bounds the pan.
// Only route vertical wheel movement there, leaving horizontal gestures alone.
extern "C" bool ImageWheel(const Byte* viewer, float dx, float dy) {
    if (!WheelZoom || !(dy * dy > dx * dx)) return false;
    // ViewerItem expects an existing selection. The gallery can be empty
    // during a transition. Use the same image and visibility checks as clicks.
    Word count = *reinterpret_cast<const Word*>(viewer + 0x220);
    Word index = *reinterpret_cast<const Word*>(viewer + 0x4a8);
    return index < count && ViewerItem(viewer)[0x2eb] == 1 && !ViewerObscured(viewer);
}

extern "C" float ImageZoomLimit(const Byte* item, float width, float height, float dpi) {
    float limit = NativeZoomLimit(item, width, height, dpi);
    // Retain higher native limits for large images and the native 1x reset.
    return WheelZoom && item[0x2eb] == 1 && limit < 8.0f ? 8.0f : limit;
}
