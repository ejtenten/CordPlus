#pragma once

// Shared with NativeCommands.cs. Only the helper publishes entries. The owner
// slot points to the immutable plugin name on its existing community card.
struct LocalCommand {
    unsigned slot, length;
    char name[32];
};

// CordPlus-only input. Option indices refer to the ordered registration at
// (revision,index). This is not a Phoenix object or an interaction payload.
struct LocalCommandValue {
    unsigned option;
    const char* text;
    unsigned length;
};

extern "C" long _InterlockedIncrement(long volatile*);
#pragma intrinsic(_InterlockedIncrement)

struct LocalCommands {
    unsigned revision, count;
    unsigned submitted, consumed, selectedRevision, index, length, optionBytes;
    char arguments[4096];
    LocalCommand entries[32 * 32];

    // Keep (revision,index) with the native result, never resolve by name on submit.
    bool read(unsigned version, unsigned i, LocalCommand& out) const volatile {
        if (!version || (version & 1) || revision != version || count > 1024 || i >= count || i >= 1024) return false;
        const auto& src = entries[i];
        out.slot = src.slot;
        out.length = src.length;
        if (out.slot >= 256 || !out.length || out.length >= sizeof(out.name)) return false;
        for (unsigned j = 0; j < out.length; ++j) {
            char c = src.name[j];
            if (!(c >= 'a' && c <= 'z') && (!j || (!(c >= '0' && c <= '9') && c != '_' && c != '-')))
                return false;
            out.name[j] = c;
        }
        out.name[out.length] = 0;
        return revision == version;
    }

    // One UI thread writes this mailbox. Only call after a confirmed LOCAL
    // selection has consumed the submit. Failure must never fall through to send.
    bool submit(unsigned version, unsigned i, const char* text, unsigned bytes,
                const LocalCommandValue* values = nullptr, unsigned size = 0) volatile {
        LocalCommand item;
        if (submitted != consumed || bytes > sizeof(arguments) || (!text && bytes) ||
            size > 25 || (size && !values) || !read(version,i,item)) return false;
        unsigned total = bytes, seen = 0;
        for (unsigned n = 0; n < size; ++n) {
            const auto& v = values[n];
            if (v.option >= 25 || (seen & (1u << v.option)) || (!v.text && v.length) ||
                v.length > sizeof(arguments) || total + 3 + v.length > sizeof(arguments)) return false;
            seen |= 1u << v.option;
            total += 3 + v.length;
        }
        for (unsigned j = 0; j < bytes; ++j) arguments[j] = text[j];
        unsigned pos = bytes;
        for (unsigned n = 0; n < size; ++n) {
            const auto& v = values[n];
            arguments[pos++] = char(v.option);
            arguments[pos++] = char(v.length);
            arguments[pos++] = char(v.length >> 8);
            for (unsigned j = 0; j < v.length; ++j) arguments[pos++] = v.text[j];
        }
        selectedRevision = version;
        index = i;
        length = bytes;
        optionBytes = total - bytes;
        _InterlockedIncrement(reinterpret_cast<volatile long*>(&submitted));
        // A retiring helper may have already drained the mailbox while we
        // copied the payload. No later submit can start on this UI thread yet.
        if (revision != version) {
            for (unsigned j = 0; j < total; ++j) arguments[j] = 0;
            return false;
        }
        return true;
    }
};
static_assert(sizeof(LocalCommand) == 40 && sizeof(LocalCommands) == 32 + 4096 + 1024 * 40);
