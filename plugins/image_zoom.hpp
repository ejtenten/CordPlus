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
#ifdef CP_101652
    // The viewer now inlines its selection and obscured-image checks.
#ifdef CP_101989
    Word index = *reinterpret_cast<const Word*>(viewer + 0x4f8);
#else
    Word index = *reinterpret_cast<const Word*>(viewer + 0x4b8);
#endif
    auto data = *reinterpret_cast<const Byte* const*>(viewer + 0x218);
    if (!data || index >= count || index > ~Word(0) / 0x2f8) return false;
    auto item = data + index * 0x2f8;
#ifdef CP_101989
    float zoom = *reinterpret_cast<const float*>(viewer + 0x55c);
    return item[0x2eb] == 1 && (item[0x2f2] >= 3 || zoom > 1.001f || viewer[0x571]);
#else
    float zoom = *reinterpret_cast<const float*>(viewer + 0x4f8);
    return item[0x2eb] == 1 && (item[0x2f2] >= 3 || zoom > 1.001f || viewer[0x50d]);
#endif
#else
    Word index = *reinterpret_cast<const Word*>(viewer + 0x4a8);
    return index < count && ViewerItem(viewer)[0x2eb] == 1 && !ViewerObscured(viewer);
#endif
}

extern "C" float ImageZoomLimit(const Byte* item, float width, float height, float dpi) {
    float limit = NativeZoomLimit(item, width, height, dpi);
    // Retain higher native limits for large images and the native 1x reset.
    return WheelZoom && item[0x2eb] == 1 && limit < 8.0f ? 8.0f : limit;
}
