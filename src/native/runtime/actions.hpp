#pragma once
#include "../gpui/types.hpp"
extern "C" long _InterlockedCompareExchange(long volatile*,long,long);
extern "C" long _InterlockedExchange(long volatile*,long);
#pragma intrinsic(_InterlockedCompareExchange, _InterlockedExchange)

// The bridge contains only bounded values. No JS or cross-process pointers
// are retained by a Phoenix component. See NativeActions.cs for the writer.
struct ActionRecord {
    Word target;
    unsigned token, placement, flags, length;
    union {
        char label[104];
        struct { unsigned color, stripe; } style;
    };
};
struct ActionSignal {
    Word revision, target, context;
    unsigned kind, token;
};
struct ActionBridge {
    unsigned sequence, revision, lastToken;
    long writing;
    unsigned reserved[3], count;
    ActionSignal events[256];
    ActionRecord records[64];
    unsigned placements, styles[7];

    bool read(unsigned version, unsigned index, Word id, unsigned place, ActionRecord& out) const volatile {
        if ((version & 1) || revision != version || index >= 64 || index >= count) return false;
        const auto& src = records[index];
        out.placement = src.placement;
        out.target = src.target;
        if (out.placement != place || (out.target && out.target != id)) return false;
        out.token = src.token;
        out.flags = src.flags;
        out.length = src.length;
        if (!out.token || out.token >> 31 || !out.length || out.length > sizeof(out.label)) return false;
        for (unsigned j = 0; j < out.length; ++j) out.label[j] = src.label[j];
        return revision == version;
    }

    // Clicks and cache events share a bounded queue. Never wait for another
    // producer in the renderer. The consumer checks the per-slot revision.
    void publish(unsigned kind, Word id, Word context, unsigned data) volatile {
        if (_InterlockedCompareExchange(&writing,1,0)) return;
        unsigned next = sequence + 1;
        auto& e = events[next % 256];
        e.revision = Word(next)*2+1;
        e.target = id;
        e.context = context;
        e.kind = kind;
        e.token = data;
        e.revision = Word(next)*2;
        sequence = next;
        _InterlockedExchange(&writing,0);
    }

    void click(unsigned token, Word id) volatile {
        unsigned version = revision;
        if (!token || (version & 1)) return;
        for (unsigned i = 0; i < 64 && i < count; ++i) {
            const auto& src = records[i];
            if (src.token != token) continue;
            Word target = src.target;
            if ((target && target != id) || (src.flags >> 31) || src.placement == 1024 || revision != version) return;
            publish(65536,id,0,token);
            return;
        }
    }
};
static_assert(sizeof(ActionRecord) == 128 && sizeof(ActionSignal) == 32);
static_assert(sizeof(ActionBridge) == 32 + 256*32 + 64*128 + 32);
