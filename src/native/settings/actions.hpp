#pragma once

#include "../gpui/types.hpp"

// A switch and its card share the same target state and handled flag.
struct Capture {
    unsigned index, entity, generation;

    union {
        unsigned prompt;

        struct {
            bool enable, handled;
        } change;
    };
};

struct Rc {
    Word strong, weak;
    Capture value;
};

struct alignas(8) Switch {
    Byte body[0xb0];
    SharedString detail;
    Byte remaining[0x240 - 0xb0 - sizeof(SharedString)];
    Rc* capture;
    Word* methods;
    Byte flags[8];
};

static_assert(sizeof(Switch) == 0x258 && sizeof(Rc) == 32);

enum Action : unsigned {
    uninstall = 64,
    cancelRemoval,
    confirmRemoval,
    showSelf,
    showOthers,
    badgeLink,
    download,
    favoriteBase = 128,
    gearBase = favoriteBase + 64,
    dismissOptions = gearBase + 8,
    optionBase
};
