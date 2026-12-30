#pragma once

#include "../settings/controls.hpp"
#include "../badges/presence.hpp"
#include "../gpui/click.hpp"

extern "C" void RowHost(void*, const char*, Word, Any*);
extern "C" void* AddHost(void*, void*);

// Keep scripts and allocations off the render path. Clicks carry only a surface and a snowflake.
static void publishTarget(unsigned placement, Word id) {
    auto view = Badges.view;
    if (!view || !(view->feed.flags & placement)) return;
    auto& feed = view->feed;
    feed.target = id;
    feed.placement = placement;
    feed.click = feed.click + 1;
}

static void pluginClick(Capture* item, Word, void*, void*) {
    if (item) publishTarget(item->index, (Word(item->generation) << 32) | item->entity);
}

static void* pluginHost(void* row, Word id, unsigned placement) {
    auto view = Badges.view;
    if (!view || !(view->feed.flags & placement)) return row;
    Div mark, named;
    stack(&mark,false,0);
    icon(&mark,"icons/Settings.svg",0x969daaff,16);
    static constexpr char key[] = "cordplus-actions";
    DivId(&named,&mark,key,sizeof(key)-1);
    DivStyle(&named)[Style::Cursor] = Style::Pointer;
    auto handle = capture(nullptr,placement);
    handle->value.entity = unsigned(id);
    handle->value.generation = unsigned(id >> 32);
    auto methods = Badges.pluginMethods;
    methods[1] = sizeof(Capture);
    methods[2] = alignof(Word);
    methods[3] = methods[4] = methods[5] = reinterpret_cast<Word>(&pluginClick);
    PushClick(Interactivity(&named) + 0x2e8,handle,methods);
    Any child;
    IntoAny(&child,&named);
    alignas(8) Byte host[0x168];
    RowHost(host,key,sizeof(key)-1,&child);
    return AddHost(row,host);
}

extern "C" bool CommunityMenu(Word id) {
    publishTarget(32,id);
#ifdef CP_MESSAGE_LOGGER
    return IsDeleted(id);
#else
    return false;
#endif
}

#ifdef CP_EDIT_HISTORY
// This is the same borrowed inner message used by the existing history renderer.
extern "C" void* CommunityBody(void* parent, void* body, const EditMessage* message) {
    auto view = Badges.view;
    if (view && message && message->id) {
        auto& feed = view->feed;
        unsigned flags = feed.flags;
        if (flags & 3) {
            unsigned next = feed.sequence + 1;
            auto& record = feed.messages[next % 64];
            record.revision = Word(next) * 2 + 1;
            record.id = message->id;
            record.channel = message->channel;
            record.edited = message->edited;
            unsigned n = 0;
            if ((flags & 2) && message->content && message->size <= 16384) {
                n = message->size > 4096 ? 4096 : unsigned(message->size);
                for (unsigned i = 0; i < n; ++i) record.text[i] = char(message->content[16 + i]);
            }
            record.length = n;
            record.revision = Word(next) * 2;
            feed.sequence = next;
        }
        if (flags & 16) parent = pluginHost(parent,message->id,16);
    }
    if (HistoryOn) return AppendHistory(parent,body,message->id);
    return AddTime(parent,body);
}
#else
extern "C" void* CommunityBody(void* parent, void* body, const void*) {
    return AddTime(parent,body);
}
#endif
