#pragma once

#include "presence.hpp"

extern "C" void* WrapMemberName(void*, void*);
extern "C" void* NewTimeRow();
extern "C" void* AddTime(void*, void*);
extern "C" Div* AddName(Div*, Div*, Any*);
static void addRowBadge(Div*, Word);
static void* addChatBadge(void*);

constexpr float rowBadgeSize = 16;
constexpr unsigned badgeCoral = 0xff7151ff;

#ifdef CP_101652
constexpr unsigned short memberSparkles = 582;
#else
constexpr unsigned short memberSparkles = 575;
#endif

// Keep a normal Leyline icon slot in the truncating name row. A small
// fractional tag distinguishes this slot from Phoenix's own Sparkles.
// The GPUI button itself always measures exactly 16 logical pixels.
constexpr float memberSlotSize = rowBadgeSize + 1.f / 64;

__declspec(noinline) static void* addRowIcons(void* row, Word id, Option location) {
    row = addIndicators(row, id, location);
    if (!showBadge(id)) return row;
    if (location == Option::chat) return addChatBadge(row);
#ifdef CP_PLATFORM
    Badge slot = {6, memberSlotSize, badgeCoral, {}, memberSparkles, 0, 1};
    return AddBadge(row, &slot);
#else
    return row;
#endif
}

// DmRowItem's optional recipient is also used for the avatar. The channel
// ID is a different field. Only a one-to-one DM (type 1) has a single user.
struct DirectItem {
    Word hasRecipient, recipient;
#ifdef CP_101989
    Byte other[0x98 - 16];
#else
    Byte other[0x88 - 16];
#endif
    unsigned short channelType;
};

extern "C" Div* DirectName(Div* out, Div* row, Any* name, const DirectItem* dm) {
    AddName(out, row, name);
    if (dm && dm->channelType == 1 && dm->hasRecipient == 1) {
        addDeviceIcons(out, devices(dm->recipient, Option::dmList), 16);
        addRowBadge(out, dm->recipient);
    }
    return out;
}

extern "C" void* MemberName(void* name, void* decoration, Word id) {
    // The horizontal row already contains the name and any guild tag.
    // Phoenix wraps it before adding it to the column above the status.
    return WrapMemberName(addRowIcons(name, id, Option::members), decoration);
}

#ifdef CP_101989
// channel-members-view has a different decoration type from the other
// member builders. Preserve its own wrapper, including for an empty row.
extern "C" void* WrapChannelMember(void*, void*);
extern "C" void* ChannelMemberName(void* name, void* decoration, Word id) {
    return WrapChannelMember(addRowIcons(name, id, Option::members), decoration);
}
#endif

extern "C" void* BeforeTime(void* row, void* time, Word id) {
    // The alternate header builds the same row inside its time wrapper.
    if (!row) row = NewTimeRow();
    return AddTime(addRowIcons(row, id, Option::chat), time);
}
