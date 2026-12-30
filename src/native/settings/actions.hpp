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
#ifdef CP_101989
    Byte remaining[0x248 - 0xb0 - sizeof(SharedString)];
#else
    Byte remaining[0x240 - 0xb0 - sizeof(SharedString)];
#endif
    Rc* capture;
    Word* methods;
    Byte flags[8];
};

#ifdef CP_101989
static_assert(sizeof(Switch) == 0x260 && sizeof(Rc) == 32);
#else
static_assert(sizeof(Switch) == 0x258 && sizeof(Rc) == 32);
#endif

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
    optionBase,
    addCommunity = 512,
    libraryMore = 513,
    communityToggle = 576,
    communityStar = 832,
    communityGear = 1088,
    libraryReview = 1344,
    communityInfo = libraryReview + 2048,
    selectCommand = 4096,
    commandBack = selectCommand + 1024,
    commandNext,
    commandCancel,
    commandRun
};
