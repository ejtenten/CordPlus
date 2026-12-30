#pragma once

#include "../runtime/optional_plugins.hpp"

extern "C" void* WrapMemberName(void*, void*);
extern "C" void* NewTimeRow();
extern "C" void* AddTime(void*, void*);
extern "C" Div* AddName(Div*, Div*, Any*);
static void* pluginHost(void*, Word, unsigned);
static void appendActions(Div*, Word, unsigned);
static void addRowBadge(Div*, Word);
static void* addMemberBadge(void*, Word);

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
        appendActions(out,dm->recipient,256);
    }
    return out;
}

extern "C" void* MemberName(void* name, void* decoration, Word id) {
    // The horizontal row already contains the name and any guild tag.
    // Phoenix wraps it before adding it to the column above the status.
    name = pluginHost(name,id,8);
    return WrapMemberName(addMemberBadge(addIndicators(name, id, Option::members), id), decoration);
}

extern "C" void* BeforeTime(void* row, void* time, Word id) {
    // The alternate header builds the same row inside its time wrapper.
    if (!row) row = NewTimeRow();
    return AddTime(pluginHost(addIndicators(row, id, Option::chat),id,512), time);
}
