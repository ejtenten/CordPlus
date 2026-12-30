#pragma once

#define CP_EDIT_HISTORY
#include <intrin.h>
#include "../src/native/runtime/imports.hpp"

// Phoenix's inner message owns an Arc<str>. Updates carry a Rust String,
// distinct from the GPUI SharedString consumed by a label.
struct EditMessage {
    Byte prefix[0x1d8];
    const Byte* content;
    Word size, id, channel, member, sent, edited;
};

struct EditString {
    Word capacity;
    const char* text;
    Word size;
};

static_assert(sizeof(EditMessage) == 0x210 && sizeof(EditString) == 24);

struct Revision {
    Word account, id, edited;
    Revision* volatile next;
    Word size;
};

// Append-only process memory. Rows can read published text while a worker
// applies a new message. Nothing here points back into Phoenix's cache.
struct EditHistory {
    volatile long writing;
    unsigned used;
    Revision* volatile buckets[4096];
    alignas(8) char storage[8 * 1024 * 1024];
};
static_assert(sizeof(EditHistory) <= 0x810000);

extern "C" {
    extern volatile Byte HistoryOn;
    extern EditHistory History;
    EditString* CloneEdit(EditString*, const EditString*);
    void* memcpy(void*, const void*, Word);
    void MakeString(SharedString*, const char*, Word);
    void RowHost(void*, const char*, Word, Any*);
    void* AddHost(void*, void*);
    void* AddTime(void*, void*);
}

namespace builtins {
    struct Plugin_edit_history : Defaults {
        static bool start() {
            HistoryOn = 1;
            return true;
        }

        static void stop() { HistoryOn = 0; }
    };
} // namespace builtins

static Revision* volatile* historyBucket(Word id) {
    return &History.buckets[((id ^ (id >> 22)) * 0x9e3779b97f4a7c15ull) >> 52];
}

// Phoenix stores Unix microseconds. FILETIME counts 100 ns ticks since 1601.
static bool editTime(Word micros, char* suffix) {
    using Convert = int (*)(const Word*, Word*);
    auto convert = reinterpret_cast<Convert>(Symbol(Module(L"kernel32.dll"), "FileTimeToLocalFileTime"));
    Word utc = (micros + 11644473600000000ull) * 10, local;
    if (!convert || !convert(&utc, &local)) return false;
    unsigned minutes = unsigned(local / 600000000 % 1440);
    unsigned hour = minutes / 60, minute = minutes % 60;
    suffix[0] = char('0' + hour / 10);
    suffix[1] = char('0' + hour % 10);
    suffix[2] = ':';
    suffix[3] = char('0' + minute / 10);
    suffix[4] = char('0' + minute % 10);
    return true;
}

static void rememberEdit(const EditMessage& before, const EditString& after, Word edited) {
    // Both Phoenix profiles use zero for None and flip bit 63 to decode
    // a present timestamp. Keep full precision when ordering revisions.
    constexpr Word timeTag = Word(1) << 63;
    if (!before.id || !before.content || !before.size || before.size > 16384 ||
        !after.text || !after.size || after.size > after.capacity ||
        !(edited & timeTag) || edited <= before.edited) return;
    edited ^= timeTag;
    if (!edited || edited > 253402300799999999ull) return;
    auto text = reinterpret_cast<const char*>(before.content + 16);
    if (before.size == after.size) {
        Word i = 0;
        while (i < before.size && text[i] == after.text[i]) ++i;
        if (i == before.size) return;
    }

    char suffix[] = " - edited 00:00";
    if (!editTime(edited, suffix + 10)) return;
    Word account = Plugins.account;
    Word size = before.size + sizeof(suffix) - 1;
    unsigned bytes = (unsigned(sizeof(Revision) + size) + 7) & ~7u;
    // The same update may reach several cached copies. Publish it only
    // once, in chronological order, without holding the lock across UI calls.
    while (_InterlockedExchange(&History.writing, 1)) _mm_pause();
    auto link = historyBucket(before.id);
    while (auto row = *link) {
        if (row->account == account && row->id == before.id && row->edited >= edited) break;
        link = &row->next;
    }
    if (!*link && bytes <= sizeof(History.storage) - History.used) {
        auto entry = reinterpret_cast<Revision*>(History.storage + History.used);
        History.used += bytes;
        entry->account = account;
        entry->id = before.id;
        entry->edited = edited;
        entry->size = size;
        entry->next = nullptr;
        auto copy = reinterpret_cast<char*>(entry + 1);
        __movsb(reinterpret_cast<Byte*>(copy), before.content + 16, before.size);
        for (unsigned i = 0; i < sizeof(suffix) - 1; ++i) copy[before.size + i] = suffix[i];
        *link = entry;
    }
    _InterlockedExchange(&History.writing, 0);
}

extern "C" EditString* CaptureEdit(EditString* out, const EditString* update,
                                  const EditMessage* message, Word edited) {
    if ((edited >> 63) && edited > message->edited) pluginEvent(32768,message->id,message->channel,0);
    if (HistoryOn) rememberEdit(*message, *update, edited);
    return CloneEdit(out, update);
}

extern "C" void* CaptureReplacement(void* out, const EditMessage* after, Word bytes,
                                    const EditMessage* before) {
    // Both authors and recipients pass through the cache. Only an edit of
    // the same message may contribute history, never a reused cache slot.
    if (before->id == after->id && before->channel == after->channel && after->content) {
        EditString text{after->size, reinterpret_cast<const char*>(after->content + 16), after->size};
        if ((after->edited >> 63) && after->edited > before->edited)
            pluginEvent(32768,before->id,before->channel,0);
        if (HistoryOn) rememberEdit(*before, text, after->edited);
    }
    return memcpy(out, after, bytes);
}

static void historyLine(Div* column, const Revision* entry) {
    // MakeString gives GPUI its own copy. Never parse old text as interactive
    // markdown, links or mentions. The current message stays fully native.
    SharedString text;
    MakeString(&text, reinterpret_cast<const char*>(entry + 1), entry->size);
    Label line;
    MakeLabel(&line, 0x12, &text, &SettingsLocation);
    line.tone = 2;
    auto style = line.body + 0x10;
    style[Style::FontStyle] = Style::Italic;
    *reinterpret_cast<unsigned*>(style + Style::TextColor) = 1;
    Color(reinterpret_cast<Hsla*>(style + Style::TextColor + 4), 0x9699a4ff);
    Div next;
    AddLabel(&next, column, &line);
    *column = next;
}

extern "C" void* AppendHistory(void* parent, void* body, Word id) {
    Div column;
    bool found = false;
    for (auto entry = *historyBucket(id); entry; entry = entry->next) {
        if (entry->id != id || entry->account != Plugins.account) continue;
        if (!found) {
            stack(&column, true, 2);
            fullWidth(&column);
            found = true;
        }
        historyLine(&column, entry);
    }
    if (found) {
        Any child;
        IntoAny(&child, &column);
        constexpr char key[] = "cordplus-edits";
#ifdef CP_101989
        alignas(8) Byte host[0x168];
#elif defined(CP_101652)
        alignas(8) Byte host[0x160];
#else
        alignas(8) Byte host[0x148];
#endif
        RowHost(host, key, sizeof(key) - 1, &child);
        parent = AddHost(parent, host);
    }
    return AddTime(parent, body);
}
