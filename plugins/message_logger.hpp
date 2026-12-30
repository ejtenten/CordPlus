#define CP_MESSAGE_LOGGER

// Phoenix owns the messages, including their lifetime on channel reload.
// Only the snowflakes of retained rows live in CordPlus's zero-filled state.
struct DeletedIds {
    volatile Word entries[16384];
};

struct CachedMessage {
    Byte prefix[0x1f8];
    Word id;
};

struct MessageSlot {
    CachedMessage* message;
    Word flags;
};

struct Timeline {
#ifdef CP_101989
    Byte prefix[0x198];
#elif defined(CP_101652)
    Byte prefix[0x188];
#else
    Byte prefix[0x178];
#endif
    Word capacity;
    MessageSlot* slots;
    Word head, count;
};

struct MessageEvent {
    Word kind, channel, id, rest[18];
};

struct EventList {
    Word capacity;
    MessageEvent* data;
    Word count;
};

struct IdList {
    Word capacity;
    Word* data;
    Word count;
};

static_assert(sizeof(MessageEvent) == 0xa8 && sizeof(DeletedIds) == 0x20000);
extern "C" {
    extern volatile Byte Logging;
    extern DeletedIds Deleted;
    bool EraseCached(Timeline*, Word);
    void* WritableMessage(MessageSlot*);
    void GrowEvents(EventList*);
    void DropIds(IdList*);
}

namespace builtins {
    struct Plugin_message_logger : Defaults {
        static bool start() {
            Logging = 1;
            return true;
        }

        // Keep already retained rows identifiable until the cache is discarded.
        static void stop() { Logging = 0; }
    };
} // namespace builtins

// Writes are serialized by the cache lock. The renderer reads concurrently.
// Never evict a marker and accidentally show a deleted row as live.
constexpr Word pending = Word(1) << 63;

static volatile Word* marker(Word id) {
    if (!id || (id & pending)) return nullptr;
    unsigned hash = unsigned((id ^ (id >> 22)) * 0x9e3779b97f4a7c15ull >> 50);
    for (unsigned i = 0; i < 64; ++i) {
        auto slot = &Deleted.entries[(hash + i) & 16383];
        Word value = *slot;
        if (!value || (value & ~pending) == id) return slot;
    }
    return nullptr;
}

extern "C" bool IsDeleted(Word id) {
    auto slot = marker(id);
    return slot && (*slot & ~pending) == id;
}

// Called only for an existing message in the current channel's deque.
// Keep the native cache revision bump and detach shared snapshots as on edit.
extern "C" bool RetainMessage(Timeline* cache, Word id, bool local) {
    auto mark = marker(id);
    if (mark && cache->head < cache->capacity && cache->count <= cache->capacity) {
        Word index = cache->head;
        for (Word n = 0; n < cache->count; ++n) {
            MessageSlot* slot = cache->slots + index;
            if (slot->message->id == id) {
                WritableMessage(slot);
                // Local confirmations already trigger a channel refresh.
                if (!local)
                    *mark = id | pending;
                else if (!*mark)
                    *mark = id;
                return true;
            }
            if (++index == cache->capacity) index = 0;
        }
    }
    return EraseCached(cache, id);
}

// The reducer has finished processing the original single/bulk delete.
// Publish a row refresh for each retained item. Leave the remaining IDs
// in the original owned vector for the normal deletion notification.
extern "C" bool RefreshDeleted(EventList* events, IdList* ids, Word channel) {
    Word remaining = 0;
    for (Word i = 0; i < ids->count; ++i) {
        Word id = ids->data[i];
        pluginEvent(16384,id,channel,0);
        auto mark = marker(id);
        if (!mark || *mark != (id | pending)) {
            if (remaining != i) ids->data[remaining] = id;
            ++remaining;
            continue;
        }
        *mark = id;
        if (events->count == events->capacity) GrowEvents(events);
        auto& event = events->data[events->count++];
#ifdef CP_101989
        event.kind = 0x1c;
#else
        event.kind = 0x1b;
#endif
        event.channel = channel;
        event.id = id;
    }
    if (remaining == ids->count) return false;
    ids->count = remaining;
    if (remaining) return false;
    DropIds(ids);
    return true;
}

// Use the native leading stripe with a transparent fill. Tint only the body.
constexpr unsigned deletedRed = 0xf23f43ff;

struct MessagePatch {
    unsigned color, stripe, hidden;
};
static MessagePatch messagePatch(Word id);

extern "C" void MarkDeleted(unsigned* style, Word id) {
    unsigned stripe = IsDeleted(id) ? deletedRed : messagePatch(id).stripe;
    if (!stripe) return;
    style[0] = 1;
    style[1] = stripe & ~255u;
    style[2] = stripe;
}

extern "C" void MarkText(Word id, Hsla* color) {
    unsigned text = IsDeleted(id) ? deletedRed : messagePatch(id).color;
    if (text) Color(color,text);
}

struct MessageBar {
    Word quickCapacity, quickItems, quickCount;
    Word extraCapacity, extraItems, extraCount;
    Byte buttons[4], trash, more, padding[2];
#ifdef CP_101989
    Byte detail[0x20];
#endif
    Word id;
    float position;
    Byte shortcuts[6], active, visible, alternate, reserved[0x14];
    Byte extraAction, options[7], publish, mode;
};

#ifdef CP_101989
static_assert(sizeof(MessageBar) == 0x90);
#else
static_assert(sizeof(MessageBar) == 0x70);
#endif

struct ChannelPane {
    unsigned kind, padding;
    Word channel;
};

struct MessageContext {
    ChannelPane* pane;
    void* window;
    void* app;
};

extern "C" {
    void* Grayscale(void* row);
    Word* NativeReactions(Word* out, const void* state);
    void* NativeActions(const MessageBar*, void* palette, Byte mode);
    void NativeClick(Byte action, MessageContext*, Word id);
    void NativeCommand(MessageContext*, Byte command, Word id, Byte shift);
    void* AcquireClient(MessageContext*);
    void ReleaseClient(void**);
#ifdef CP_101989
    extern const Byte LocalLocation;
    void RemoveLocal(void** client, Word* action, Word count, Word* channel, Word* id, const Byte* location);
#else
    void RemoveLocal(void** client, Word channel, Word id);
#endif
}

extern "C" void* FilterMedia(void* row, Word id, bool hovered) {
    return row && !hovered && IsDeleted(id) ? Grayscale(row) : row;
}

extern "C" Word* FilterReactions(Word* out, const void* state, const CachedMessage* message) {
    if (!message || !IsDeleted(message->id)) return NativeReactions(out, state);
    *out = 2; // Empty native reaction bar
    return out;
}

extern "C" void* MessageActions(const MessageBar* bar, void* palette, Byte mode) {
    if (!IsDeleted(bar->id)) {
        unsigned hidden = messagePatch(bar->id).hidden;
        if (!hidden) return NativeActions(bar, palette, mode);
        MessageBar copy = *bar;
        if (hidden & 1) copy.quickCount = 0;
        if (hidden & 2) copy.trash = 0;
        if (hidden & 4) copy.more = 0;
        return NativeActions(&copy,palette,mode);
    }
    // The renderer borrows both vectors. Leave the owner's lengths intact
    // so Phoenix can still release every original item after rendering.
    MessageBar local = *bar;
    local.quickCount = local.extraCount = 0;
    for (auto& button : local.buttons)
        button = 0;
    for (auto& shortcut : local.shortcuts)
        shortcut = 0;
    local.more = local.alternate = local.extraAction = 0;
    local.publish = 2;
    local.trash = 1;
    return NativeActions(&local, palette, mode);
}

#ifdef CP_101989
extern "C" bool LocalTrashTitle(SharedString* out, Word id) {
    if (!IsDeleted(id)) return false;
#else
extern "C" bool LocalTrashTitle(SharedString* out, const MessageBar* bar) {
    if (!IsDeleted(bar->id)) return false;
#endif
    *out = literal("Remove from cache");
    return true;
}

static void removeLogEntry(MessageContext* context, Word id) {
    if (context->pane->kind != 1) return;
    // Use only the local cache operation. A stale click must still see
    // the marker and must never reach the normal Discord delete command.
    Word channel = context->pane->channel;
    void* client = AcquireClient(context);
#ifdef CP_101989
    // Only the local cache reducer, never the outer confirmation handler.
    Word action[] = {1, channel, 0, 11};
    RemoveLocal(&client, action, 1, &channel, &id, &LocalLocation);
#else
    RemoveLocal(&client, channel, id);
#endif
    ReleaseClient(&client);
}

extern "C" void MessageClick(Byte action, MessageContext* context, Word id) {
    if (!IsDeleted(id)) return NativeClick(action, context, id);
    constexpr Byte trash = 15;
    if (action == trash) removeLogEntry(context, id);
}

// Phoenix's command 7 menu constructor captures one opaque word. Tag it
// so an ordinary menu opened before deletion cannot remove a retained row.
constexpr Word logAction = 1ull << 63;

struct alignas(8) MenuItem {
#ifdef CP_101989
    Byte data[0x220];
#elif defined(CP_101652)
    Byte data[0x218];
#else
    Byte data[0x210];
#endif
};

struct MenuGroup {
    Word capacity;
    MenuItem* items;
    Word count;
};

static_assert(sizeof(MenuGroup) == 0x18);
extern "C" {
    void MenuCommandItem(MenuItem*, void*, SharedString*, Word);
    void MenuItemId(MenuItem*, MenuItem*, const char*, Word);
    void MenuItemIcon(MenuItem*, MenuItem*, unsigned short);
    void PushMenuItem(MenuGroup*, MenuItem*);
    void PushMenuGroup(void*, MenuGroup*);
}

extern "C" void AppendLogRemoval(void* groups, void* owner, Word id) {
    MenuItem item, named;
    auto label = literal("Remove from cache");
    constexpr static char key[] = "remove-from-log";
    MenuCommandItem(&item, owner, &label, id | logAction);
    MenuItemId(&named, &item, key, sizeof(key) - 1);
#ifdef CP_101652
    MenuItemIcon(&item, &named, 0x288);
#else
    MenuItemIcon(&item, &named, 0x281);
#endif
    // Phoenix flattens Vec<Vec<MenuItem>> after building the menu. Both
    // vectors own their allocations and are moved into the native renderer.
    MenuGroup group = {0, reinterpret_cast<MenuItem*>(alignof(MenuItem)), 0};
    PushMenuItem(&group, &item);
    PushMenuGroup(groups, &group);
}

static bool pluginCommand(Word value);

extern "C" void MessageCommand(MessageContext* context, Byte command, Word id, Byte shift) {
    if (command == 7 && pluginCommand(id)) return;
    if (command == 7 && (id & logAction)) {
        id &= ~logAction;
        if (IsDeleted(id)) removeLogEntry(context, id);
        return;
    }
    if (!IsDeleted(id)) NativeCommand(context, command, id, shift);
}
