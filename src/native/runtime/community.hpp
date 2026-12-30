#pragma once

#include "../settings/controls.hpp"
#include "../badges/presence.hpp"
#include "../gpui/click.hpp"

extern "C" void RowHost(void*, const char*, Word, Any*);
extern "C" void* AddHost(void*, void*);

extern "C" void MakeString(SharedString*, const char*, Word);

static inline void pluginEvent(unsigned kind, Word id, Word context, unsigned data) {
    auto view = Badges.view;
    if (view && id && (view->feed.flags & kind)) view->bridge.publish(kind,id,context,data);
}

// GPUI borrows element IDs. Only the caption is copied into an owned string.
struct ActionKeys {
    char keys[64][16] = {};
    constexpr ActionKeys() {
        for (unsigned i = 0; i < 64; ++i) {
            for (unsigned j = 0; j < 13; ++j) keys[i][j] = "cordplus-act-"[j];
            keys[i][13] = char('0' + i/10);
            keys[i][14] = char('0' + i%10);
        }
    }
};
static constexpr ActionKeys actionKeys;

__declspec(noinline) static void actionButton(Div* row, const ActionRecord& record, unsigned index, Word id) {
    Div seed, child;
    stack(&seed,false,0);
    auto style = DivStyle(&seed);
    style[Style::AlignItems] = Style::Center;
    length(style,Style::PaddingLeft,5);
    length(style,Style::PaddingRight,5);
    for (unsigned i = 0; i < 4; ++i) length(style,Style::CornerRadii + i*8,4);
    SharedString text;
    MakeString(&text,record.label,record.length);
    Label label;
    MakeLabel(&label,0x12,&text,&SettingsLocation);
    bool badge = (record.flags >> 31) != 0;
    label.tone = badge ? 2 : 1;
    AddLabel(&child,&seed,&label);
    if (badge) {
        append(row,&child);
        return;
    }
    Div blocker, named, button;
    Occlude(&blocker,&child);
    DivId(&named,&blocker,actionKeys.keys[index],15);
    hoverBackground(&button,&named,0x858ea338);
    DivStyle(&button)[Style::Cursor] = Style::Pointer;
    auto handle = capture(nullptr,record.token | 0x80000000u);
    handle->value.entity = unsigned(id);
    handle->value.generation = unsigned(id >> 32);
    handle->value.prompt = unsigned(Badges.view->accountGeneration);
    auto methods = Badges.pluginMethods;
    methods[0] = 0;
    methods[1] = sizeof(Capture);
    methods[2] = alignof(Word);
    methods[3] = methods[4] = methods[5] = reinterpret_cast<Word>(&CheckPlugin);
    PushClick(Interactivity(&button) + 0x2e8,handle,methods);
    append(row,&button);
}

static bool hasActions(unsigned place) {
    return Badges.view && (Badges.view->feed.flags & 65536) && (Badges.view->bridge.placements & place);
}

__declspec(noinline) static bool actionRow(Div* out, Word id, unsigned place) {
    if ((!id && place != 128 && place != 2048) || !hasActions(place)) return false;
    auto& bridge = Badges.view->bridge;
    unsigned version = bridge.revision;
    bool started = false;
    for (unsigned i = 0; i < 64 && i < bridge.count; ++i) {
        ActionRecord record;
        if (!bridge.read(version,i,id,place,record)) continue;
        if (!started) {
            stack(out,false,4);
            auto style = DivStyle(out);
            style[Style::AlignItems] = Style::Center;
            style[Style::FlexWrap] = Style::Wrap;
            started = true;
        }
        actionButton(out,record,i,id);
    }
    return started;
}

static void appendActions(Div* row, Word id, unsigned placement) {
    Div buttons;
    if (actionRow(&buttons,id,placement)) append(row,&buttons);
}

static void* pluginHost(void* row, Word id, unsigned placement) {
    Div buttons;
    if (!actionRow(&buttons,id,placement)) return row;
    Any child;
    IntoAny(&child,&buttons);
    alignas(8) Byte host[0x168];
    static constexpr char key[] = "cordplus-actions";
    RowHost(host,key,sizeof(key)-1,&child);
    return AddHost(row,host);
}

#ifdef CP_MESSAGE_LOGGER
// The helper sorts registrations by priority. Pick each color independently
// and combine hide requests. A concurrent change preserves the original UI.
static MessagePatch messagePatch(Word id) {
    MessagePatch result = {};
    if (!id || !hasActions(1024)) return result;
    auto& bridge = Badges.view->bridge;
    unsigned version = bridge.revision;
    if (version & 1) return result;
    for (unsigned i = 0; i < 64 && i < bridge.count; ++i) {
        const auto& entry = bridge.records[i];
        if (entry.placement != 1024 || entry.length != 8) continue;
        Word target = entry.target;
        if (target && target != id) continue;
        if (!result.color) result.color = entry.style.color;
        if (!result.stripe) result.stripe = entry.style.stripe;
        result.hidden |= entry.flags & 7;
    }
    return version == bridge.revision ? result : MessagePatch{};
}

// The command's opaque argument carries a serial, never a pointer or a
// truncated message ID. Reusing the slot retires the previous callback.
constexpr Word pluginCommandTag = 0xfffffff000000000ull;

static bool pluginCommand(Word value) {
    if ((value >> 32) != (pluginCommandTag >> 32)) return false;
    unsigned serial = unsigned(value);
    auto& choice = Badges.choices[serial % 32];
    if (choice.serial == serial && choice.token && Badges.view) {
        Badges.view->bridge.click(choice.token,choice.id);
        choice.token = 0;
    }
    return true;
}

__declspec(noinline) static void appendMenuActions(void* groups, void* owner, Word id) {
    auto& bridge = Badges.view->bridge;
    unsigned version = bridge.revision;
    MenuGroup group = {0, reinterpret_cast<MenuItem*>(alignof(MenuItem)), 0};
    for (unsigned i = 0; i < 64 && i < bridge.count && group.count < 32; ++i) {
        ActionRecord record;
        if (!bridge.read(version,i,id,32,record) || record.flags >> 31) continue;
        unsigned serial = ++Badges.menuSerial;
        Badges.choices[serial % 32] = {id,record.token,serial};
        MenuItem item, named;
        SharedString label;
        MakeString(&label,record.label,record.length);
        MenuCommandItem(&item,owner,&label,pluginCommandTag | serial);
        MenuItemId(&named,&item,actionKeys.keys[i],15);
        PushMenuItem(&group,&named);
    }
    if (group.count) PushMenuGroup(groups,&group);
}
#endif

extern "C" bool CommunityMenu(Word id, void* groups, void* owner) {
#ifdef CP_MESSAGE_LOGGER
    if (IsDeleted(id)) return true;
    if (id && groups && owner && Badges.view && (Badges.view->feed.flags & 65536))
        appendMenuActions(groups,owner,id);
#else
    (void)id; (void)groups; (void)owner;
#endif
    return false;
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
                while (n && n < message->size && (message->content[16+n] & 0xc0) == 0x80) --n;
                for (unsigned i = 0; i < n; ++i) record.text[i] = char(message->content[16 + i]);
            }
            record.length = n;
            record.revision = Word(next) * 2;
            feed.sequence = next;
        }
        if (flags & 65536) parent = pluginHost(parent,message->id,16);
    }
    if (HistoryOn) return AppendHistory(parent,body,message->id);
    return AddTime(parent,body);
}
#else
extern "C" void* CommunityBody(void* parent, void* body, const void*) {
    return AddTime(parent,body);
}
#endif
